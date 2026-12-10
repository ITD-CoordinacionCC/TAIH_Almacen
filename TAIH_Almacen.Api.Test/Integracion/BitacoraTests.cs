using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class BitacoraTests
{
    [ConReplica]
    public async Task ReconstruyeAjustePorActorYFechaYConservaLaEvidenciaOriginal()
    {
        var administrador = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        var escritor = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var replica = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        await using var db = NpgsqlDataSource.Create(administrador);
        var solicitante = Guid.NewGuid();
        var aprobador = Guid.NewGuid();
        var folio = solicitante.ToString("N")[..18];
        var firma = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string,string?>
            { ["ConnectionStrings:AlmacenLectura"] = replica, ["ConnectionStrings:AlmacenEscritura"] = escritor }));
            host.ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer="prueba",ValidAudience="almacen",IssuerSigningKey=firma }));
        });
        using var api = fabrica.CreateClient();
        var ruta = "/api/bitacora?folio="+folio;
        var desde = DateTimeOffset.UtcNow.AddMinutes(-1);
        try
        {
            await Sql("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @s,@folio,'CU-39',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@s,@folio,'CENTRAL');
                INSERT INTO almacen.conteo_fisico(id,folio,tipo,programado_para,responsable_id) VALUES(@s,@folio,'CICLICO',current_date,@a);
                INSERT INTO almacen.conteo_detalle(id,conteo_id,articulo_id,ubicacion_id,cantidad_sistema,cantidad_contada,ajuste_solicitado_por)
                    VALUES(@s,@s,@s,@s,10,8,@s);
                UPDATE almacen.conteo_detalle SET ajuste_autorizado_por=@a WHERE id=@s;
                """);
            Assert.Equal(HttpStatusCode.Unauthorized,(await api.GetAsync(ruta)).StatusCode);
            Identificar("almacen.inventario.leer");
            Assert.Equal(HttpStatusCode.Forbidden,(await api.GetAsync(ruta)).StatusCode);
            Identificar("almacen.auditoria.leer");
            var historial = await Esperar(2);
            Assert.Equal(new[] { "AJUSTE_SOLICITADO","AJUSTE_AUTORIZADO" },historial.Select(e=>e.Accion));
            var original = historial[0];
            Assert.Equal(solicitante,original.Actor);
            Assert.Equal(aprobador,historial[1].Actor);
            var soloAprobacion = await api.GetFromJsonAsync<EventoBitacora[]>(ruta+$"&actor={aprobador}&desde={desde.UtcDateTime:O}");
            Assert.Equal(historial[1].Id,Assert.Single(soloAprobacion!).Id);
            Assert.Empty((await api.GetFromJsonAsync<EventoBitacora[]>(ruta+$"&hasta={desde.UtcDateTime:O}"))!);
            var operacion = Guid.NewGuid();
            var reportar = $"/api/bitacora/{original.Id}/adjuntos-faltantes/{operacion}";
            var cuerpo = new { referencia="Acta firmada de conteo" };
            Assert.Equal(HttpStatusCode.Forbidden,(await api.PutAsJsonAsync(reportar,cuerpo)).StatusCode);
            Identificar("almacen.auditoria.leer","almacen.auditoria.reportar");
            var respuestas = await Task.WhenAll(api.PutAsJsonAsync(reportar,cuerpo),api.PutAsJsonAsync(reportar,cuerpo));
            var ids = await Task.WhenAll(respuestas.Select(async r =>
                (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64()));
            Assert.Equal(ids[0],ids[1]);
            Assert.Equal(HttpStatusCode.Conflict,(await api.PutAsJsonAsync(reportar,new { referencia="Otra acta" })).StatusCode);
            historial = await Esperar(3);
            Assert.Equal(original.Id,historial[2].AntecedenteId);
            Assert.Equal(original.Detalle.ToString(),historial[0].Detalle.ToString());
            await using var operativa = NpgsqlDataSource.Create(escritor);
            foreach (string sql in new[] { "UPDATE almacen.bitacora SET accion='X' WHERE id=@id","DELETE FROM almacen.bitacora WHERE id=@id" })
            {
                await using var modificar = operativa.CreateCommand(sql);
                modificar.Parameters.AddWithValue("id",original.Id);
                var error = await Assert.ThrowsAsync<PostgresException>(() => modificar.ExecuteNonQueryAsync());
                Assert.Equal("42501",error.SqlState);
            }
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.bitacora WHERE folio=@folio AND antecedente_id IS NOT NULL;
                DELETE FROM almacen.bitacora WHERE folio=@folio;
                DELETE FROM almacen.conteo_detalle WHERE id=@s;
                DELETE FROM almacen.conteo_fisico WHERE id=@s;
                DELETE FROM almacen.ubicacion WHERE id=@s;
                DELETE FROM almacen.articulo WHERE id=@s;
                """);
        }

        void Identificar(params string[] permisos)
        {
            var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim("sub",aprobador.ToString()));
            var token=new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(5),
                signingCredentials:new SigningCredentials(firma,SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
        }

        async Task<EventoBitacora[]> Esperar(int cantidad)
        {
            using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                var filas=await api.GetFromJsonAsync<EventoBitacora[]>(ruta,plazo.Token);
                if (filas!.Length>=cantidad) return filas;
                await Task.Delay(100,plazo.Token);
            }
        }

        async Task Sql(string sql)
        {
            await using var cmd=db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("s",solicitante);
            cmd.Parameters.AddWithValue("a",aprobador);
            cmd.Parameters.AddWithValue("folio",folio);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
