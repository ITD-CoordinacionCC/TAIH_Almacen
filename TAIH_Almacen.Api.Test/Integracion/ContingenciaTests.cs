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
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ContingenciaTests
{
    [ConReplica]
    public async Task ConciliaRecepcionYSalidaUnaVezYEscalaDiferenciasSinAlterarSaldos()
    {
        var actor = Guid.NewGuid();
        string clave = actor.ToString("N")[..14];
        var fisica = DateTimeOffset.UtcNow.AddHours(-3);
        var digitalEntrada = clave+"E";
        var digitalSalida = clave+"S";
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        var firma = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")
            }));
            host.ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer="prueba",ValidAudience="almacen",IssuerSigningKey=firma }));
        });
        using var api = fabrica.CreateClient();
        string ruta = "/api/contingencias/"+clave;
        var entrada = Captura("RECEPCION",8,18);
        var salida = Captura("SALIDA",3,15);
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized,(await api.PutAsJsonAsync(ruta,entrada)).StatusCode);
            Identificar("almacen.contingencia.capturar","almacen.contingencia.leer");
            (await api.PutAsJsonAsync(ruta,entrada)).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(ruta,entrada)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Forbidden,(await Conciliar(ruta,digitalEntrada)).StatusCode);
            Identificar("almacen.contingencia.capturar","almacen.contingencia.leer","almacen.contingencia.conciliar");
            await Conflicto(await Conciliar(ruta,digitalEntrada),"DOCUMENTO_PENDIENTE");
            await Sql("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @id,@clave,'CU-41',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@id,@clave,'CENTRAL');
                INSERT INTO almacen.recepcion(id,folio,recibido_por,estado,origen) VALUES(@id,@entrada,@id,'ACEPTADA','DONACION');
                INSERT INTO almacen.salida(id,folio,tipo,entregado_por) VALUES(@id,@salida,'TRASPASO_SUBALMACEN',@id);
                """);
            await Conflicto(await Conciliar(ruta,digitalEntrada),"MOVIMIENTO_PENDIENTE");
            await Sql("""
                INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(@id,@id,15);
                INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
                    VALUES('ENTRADA',@id,@id,8,18,'RECEPCION',@id,@id),('TRASPASO_SALIDA',@id,@id,3,15,'SALIDA',@id,@id);
                """);
            var concurrentes = await Task.WhenAll(Conciliar(ruta,digitalEntrada),Conciliar(ruta,digitalEntrada));
            Assert.All(concurrentes,r => Assert.Equal(HttpStatusCode.OK,r.StatusCode));
            var conciliada = await Esperar(clave,"CONCILIADA");
            Assert.Equal(digitalEntrada,conciliada.GetProperty("folio_digital").GetString());
            var ocurrido = conciliada.GetProperty("ocurrido_en").GetDateTimeOffset();
            Assert.True((ocurrido-fisica).Duration()<TimeSpan.FromMilliseconds(1));
            Assert.True(conciliada.GetProperty("capturada_en").GetDateTimeOffset()>ocurrido);
            await Conflicto(await api.PutAsJsonAsync(ruta,Captura("RECEPCION",9,19)),"FOLIO_EN_CONFLICTO");
            (await api.PutAsJsonAsync(ruta+"2",entrada)).EnsureSuccessStatusCode();
            await Conflicto(await Conciliar(ruta+"2",digitalEntrada),"DOCUMENTO_YA_CONCILIADO");
            (await api.PutAsJsonAsync(ruta+"3",Captura("SALIDA",3,12))).EnsureSuccessStatusCode();
            await Conflicto(await Conciliar(ruta+"3",digitalSalida),"DIFERENCIA_CON_MOVIMIENTO");
            await Conflicto(await Conciliar(ruta+"3",digitalSalida),"DIFERENCIA_CON_MOVIMIENTO");
            var escalada = await Esperar(clave+"3","ESCALADA");
            Assert.Equal(1,escalada.GetProperty("incidencias").GetArrayLength());
            (await api.PutAsJsonAsync(ruta+"4",salida)).EnsureSuccessStatusCode();
            (await Conciliar(ruta+"4",digitalSalida)).EnsureSuccessStatusCode();
            Assert.Equal(15m,await Sql("SELECT cantidad FROM almacen.existencia WHERE articulo_id=@id"));
            Assert.Equal(2L,await Sql("SELECT count(*) FROM almacen.movimiento WHERE articulo_id=@id"));
            Assert.Equal(1L,await Sql("SELECT count(*) FROM almacen.bitacora WHERE folio=@clave AND accion='CONTINGENCIA_CONCILIADA'"));
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.incidencia_contingencia WHERE reportada_por=@id;
                DELETE FROM almacen.registro_contingencia WHERE registrado_por=@id;
                DELETE FROM almacen.movimiento WHERE articulo_id=@id;
                DELETE FROM almacen.existencia WHERE articulo_id=@id;
                DELETE FROM almacen.recepcion WHERE id=@id;
                DELETE FROM almacen.salida WHERE id=@id;
                DELETE FROM almacen.ubicacion WHERE id=@id;
                DELETE FROM almacen.articulo WHERE id=@id;
                DELETE FROM almacen.bitacora WHERE usuario_id=@id;
                """);
        }

        object Captura(string tipo,decimal cantidad,decimal saldoFinal) => new
        {
            tipo, fechaFisica=fisica, responsableFisico=actor, contraparte="Servicio de prueba",
            partidas=new[] { new { articulo=clave,ubicacion=clave,cantidad,saldoFinal } }
        };
        Task<HttpResponseMessage> Conciliar(string direccion,string folioDigital) =>
            api.PutAsJsonAsync(direccion+"/conciliacion",new { folioDigital });

        static async Task Conflicto(HttpResponseMessage respuesta,string causa)
        {
            Assert.Equal(HttpStatusCode.Conflict,respuesta.StatusCode);
            Assert.Equal(causa,(await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("resultado").GetString());
        }

        async Task<JsonElement> Esperar(string folio,string estado)
        {
            using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                var registros=await api.GetFromJsonAsync<JsonElement[]>("/api/contingencias?folio="+folio,plazo.Token);
                if (registros is [var registro] && registro.GetProperty("estado").GetString()==estado) return registro;
                await Task.Delay(100,plazo.Token);
            }
        }

        void Identificar(params string[] permisos)
        {
            var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim("sub",actor.ToString()));
            var token=new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(5),
                signingCredentials:new SigningCredentials(firma,SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
        }

        async Task<object?> Sql(string sql)
        {
            await using var cmd=db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("id",actor);
            cmd.Parameters.AddWithValue("clave",clave);
            cmd.Parameters.AddWithValue("entrada",digitalEntrada);
            cmd.Parameters.AddWithValue("salida",digitalSalida);
            return await cmd.ExecuteScalarAsync();
        }
    }
}
