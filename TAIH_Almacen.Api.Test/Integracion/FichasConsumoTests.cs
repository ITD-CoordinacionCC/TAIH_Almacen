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
using TAIH_Almacen.Api.Controllers;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class FichasConsumoTests
{
    [ConReplica]
    public async Task ConservaVersionesClinicasYBloqueaLaAprobacionIncompleta()
    {
        var tipo = Guid.NewGuid();
        var articulo = Guid.NewGuid();
        var otro = Guid.NewGuid();
        var primera = Guid.NewGuid();
        var segunda = Guid.NewGuid();
        var desde = new DateOnly(2025,1,1);
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")
            }));
            host.ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer="prueba", ValidAudience="almacen", IssuerSigningKey=llave }));
        });
        using var api = fabrica.CreateClient();
        var borrador = new FichasConsumoController.Borrador(tipo,"CONSULTA",desde,[articulo,otro],[new(articulo,2)]);
        var aprobar = new { evidenciaClinica="ACTA-CU45" };
        string ruta = $"/api/fichas-consumo/{primera}";
        try
        {
            await Sql("""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES(@tipo,'CU45','Servicio','URG');
                INSERT INTO almacen.tipo_atencion(id,area_id,clave,nombre) VALUES(@tipo,@tipo,'CONS','Consulta');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT a,left(a::text,25),'Prueba CU-45',c.id,'PZA' FROM unnest(ARRAY[@a,@b]) a
                    CROSS JOIN almacen.categoria c WHERE c.clave='CURACION';
                """);
            Assert.Equal(HttpStatusCode.Unauthorized,(await api.PutAsJsonAsync(ruta,borrador)).StatusCode);
            Identificar("almacen.consumo.configurar","almacen.consumo.leer");
            (await api.PutAsJsonAsync(ruta,borrador)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Forbidden,(await api.PutAsJsonAsync(ruta+"/aprobacion",aprobar)).StatusCode);
            var incompleta = await Esperar(ruta,primera);
            Assert.False(incompleta.GetProperty("completa").GetBoolean());
            Identificar("almacen.consumo.configurar","almacen.consumo.leer","almacen.consumo.aprobar");
            Assert.Equal(HttpStatusCode.Conflict,(await api.PutAsJsonAsync(ruta+"/aprobacion",aprobar)).StatusCode);
            var completa = borrador with { Consumos=[new(articulo,2),new(otro,1)] };
            (await api.PutAsJsonAsync(ruta,completa)).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(ruta+"/aprobacion",aprobar)).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(ruta+"/aprobacion",aprobar)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict,(await api.PutAsJsonAsync(ruta,borrador)).StatusCode);
            string nueva = $"/api/fichas-consumo/{segunda}";
            (await api.PutAsJsonAsync(nueva,completa with { VigenteDesde=desde.AddMonths(1),Consumos=[new(articulo,3),new(otro,1)] })).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(nueva+"/aprobacion",aprobar)).EnsureSuccessStatusCode();
            string vigente = $"/api/fichas-consumo/vigente/{tipo}?fecha=";
            var version2 = await Esperar(vigente+"2025-02-01",segunda);
            var version1 = await Esperar(vigente+"2025-01-31",primera);
            Assert.Equal(2m,Cantidad(version1));
            Assert.Equal(3m,Cantidad(version2));
            Assert.Equal(HttpStatusCode.NotFound,(await api.GetAsync(vigente+"2024-12-31")).StatusCode);
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.ficha_consumo_insumo WHERE articulo_id IN (@a,@b);
                DELETE FROM almacen.ficha_consumo WHERE tipo_atencion_id=@tipo;
                DELETE FROM almacen.tipo_atencion WHERE id=@tipo;
                DELETE FROM almacen.area_ref WHERE area_id=@tipo;
                DELETE FROM almacen.articulo WHERE id IN (@a,@b);
                """);
        }

        decimal Cantidad(JsonElement ficha) => ficha.GetProperty("insumos").EnumerateArray()
            .Single(i=>i.GetProperty("articuloId").GetGuid()==articulo).GetProperty("cantidad").GetDecimal();

        async Task<JsonElement> Esperar(string direccion,Guid version)
        {
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                using var respuesta=await api.GetAsync(direccion,plazo.Token);
                if (respuesta.StatusCode!=HttpStatusCode.NotFound)
                {
                    var datos=await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(plazo.Token);
                    if (datos.GetProperty("id").GetGuid()==version) return datos;
                }
                await Task.Delay(100,plazo.Token);
            }
        }

        void Identificar(params string[] permisos)
        {
            var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim("sub",tipo.ToString()));
            var token=new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(5),
                signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
        }

        async Task Sql(string sql)
        {
            await using var cmd=db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("tipo",tipo);
            cmd.Parameters.AddWithValue("a",articulo);
            cmd.Parameters.AddWithValue("b",otro);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
