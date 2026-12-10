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
        var id = Guid.NewGuid();
        var clave = id.ToString("N")[..18];
        await using var principal = NpgsqlDataSource.Create(escritura);
        await using var replica = NpgsqlDataSource.Create(lectura);
        await using var modo = replica.CreateCommand("SELECT pg_is_in_recovery()");
        Assert.Equal(true, await modo.ExecuteScalarAsync());

        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:AlmacenLectura"] = lectura, ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA" }));
            host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", options => options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave
                }));
        });
        using var cliente = fabrica.CreateClient();
        string ruta = $"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={clave}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync(ruta)).StatusCode);
        var token = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.inventario.leer")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));

        try
        {
            await using var insertar = principal.CreateCommand("""
                INSERT INTO almacen.articulo (id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @id,@clave,'Prueba CU-35',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion (clave,almacen) VALUES (@clave,'CENTRAL'),(@clave || '-S','SUBALMACEN');
                INSERT INTO almacen.existencia (id,articulo_id,ubicacion_id,cantidad)
                    SELECT @id,@id,id,95 FROM almacen.ubicacion WHERE clave=@clave;
                INSERT INTO almacen.existencia (articulo_id,ubicacion_id,cantidad)
                    SELECT @id,id,50 FROM almacen.ubicacion WHERE clave=@clave || '-S';
                INSERT INTO almacen.requisicion_interna (id,folio,area_solicitante_id,modulo_origen,solicitado_por)
                    VALUES (@id,@clave,@id,'ALM',@id);
                INSERT INTO almacen.requisicion_detalle (id,requisicion_id,articulo_id,cantidad_solicitada)
                    VALUES (@id,@id,@id,20);
                INSERT INTO almacen.reserva_inventario (requisicion_detalle_id,existencia_id,cantidad,creado_por)
                    VALUES (@id,@id,20,@id);
                INSERT INTO almacen.cuarentena (existencia_id,cantidad,motivo,registrado_por)
                    VALUES (@id,5,'Prueba CU-35',@id);
                """);
            insertar.Parameters.AddWithValue("id", id);
            insertar.Parameters.AddWithValue("clave", clave);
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
            Assert.Equal(95m, saldo.Fisico);
            Assert.Equal(20m, saldo.Reservado);
            Assert.Equal(5m, saldo.Cuarentena);
            Assert.Equal(70m, saldo.Libre);

            await using var inactivar = principal.CreateCommand("UPDATE almacen.articulo SET activo = false WHERE id = $1");
            inactivar.Parameters.Add(new NpgsqlParameter { Value = id });
            await inactivar.ExecuteNonQueryAsync();
            do
            {
                saldo = Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>(ruta, plazo.Token))!);
                if (saldo.Libre > 0) await Task.Delay(100, plazo.Token);
            } while (saldo.Libre > 0);
            Assert.Equal(0m, saldo.Libre);
            Assert.Equal(75m, saldo.NoSurtible);
            Assert.Equal(5m, saldo.Cuarentena);
            Assert.Empty((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&estado=Libre"))!);
            Assert.Empty((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&lote=OTRO"))!);
        }
        finally
        {
            await using var limpiar = principal.CreateCommand("""
                DELETE FROM almacen.cuarentena WHERE existencia_id=@id;
                DELETE FROM almacen.reserva_inventario WHERE existencia_id=@id;
                DELETE FROM almacen.requisicion_detalle WHERE id=@id;
                DELETE FROM almacen.requisicion_interna WHERE id=@id;
                DELETE FROM almacen.existencia WHERE articulo_id=@id;
                DELETE FROM almacen.articulo WHERE id=@id;
                DELETE FROM almacen.ubicacion WHERE clave IN (@clave,@clave || '-S');
                """);
            limpiar.Parameters.AddWithValue("id", id);
            limpiar.Parameters.AddWithValue("clave", clave);
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
