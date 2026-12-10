using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConReplicaAttribute : FactAttribute
{
    public ConReplicaAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")))
            Skip = "Requiere las conexiones de prueba a la principal y a su réplica.";
    }
}

public class InventarioReplicaTests
{
    [ConReplica]
    public async Task ConsultaHttpLeeElSaldoDeSuAlmacenDesdeLaReplica()
    {
        string escritura = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        string lectura = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        var clave = Guid.NewGuid().ToString();
        await using var principal = NpgsqlDataSource.Create(escritura);
        await using var replica = NpgsqlDataSource.Create(lectura);
        await using var modo = replica.CreateCommand("SELECT pg_is_in_recovery()");
        Assert.Equal(true, await modo.ExecuteScalarAsync());

        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:AlmacenLectura"] = lectura, ["Inventario:Modelo"] = "Anterior" }));
            host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", options => options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave
                }));
        });
        using var cliente = fabrica.CreateClient();
        string ruta = $"/api/inventario?unidad=TEST&almacen=A&clave={clave}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync(ruta)).StatusCode);
        var token = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.inventario.leer")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));

        try
        {
            await using var insertar = principal.CreateCommand("""
                INSERT INTO almacen.existencia (unidad,almacen,clave,ubicacion,fisico,reservado,no_surtible)
                VALUES ('TEST','A',$1,'A1',95,20,5), ('TEST','B',$1,'B1',50,0,0)
                """);
            insertar.Parameters.Add(new NpgsqlParameter { Value = clave });
            await insertar.ExecuteNonQueryAsync();
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Existencia[] saldos;
            do
            {
                saldos = (await cliente.GetFromJsonAsync<Existencia[]>(ruta, plazo.Token))!;
                if (saldos.Length == 0) await Task.Delay(100, plazo.Token);
            } while (saldos.Length == 0);
            var saldo = Assert.Single(saldos);
            Assert.Null(saldo.Lote);
            Assert.Equal(70m, saldo.Libre);
            Assert.Empty((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&lote=OTRO"))!);
        }
        finally
        {
            await using var limpiar = principal.CreateCommand("DELETE FROM almacen.existencia WHERE unidad = 'TEST' AND clave = $1");
            limpiar.Parameters.Add(new NpgsqlParameter { Value = clave });
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
