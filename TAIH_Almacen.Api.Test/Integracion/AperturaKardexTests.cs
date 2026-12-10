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
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class AperturaKardexTests
{
    [ConReplica]
    public async Task AperturaConciliadaSeAcreditaUnaVezYSuComprobanteExplicaElSaldo()
    {
        var escritura = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        var lectura = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        await using var db = NpgsqlDataSource.Create(escritura);
        var id = Guid.NewGuid();
        var observado = Guid.NewGuid();
        var clave = id.ToString("N")[..18];
        var corte = DateTimeOffset.UtcNow.AddMinutes(-1);
        var partida = new PartidaApertura(clave, clave, null, 20, 20);
        var datos = new DatosApertura(clave, corte, 20, [partida]);
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = lectura,
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR") ?? escritura,
                ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA"
            }));
            host.ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave }));
        });
        using var cliente = fabrica.CreateClient();
        try
        {
            await using var preparar = db.CreateCommand("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @id,@clave,'Apertura',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,almacen,clave) VALUES (@id,'CENTRAL',@clave);
                """);
            preparar.Parameters.AddWithValue("id", id);
            preparar.Parameters.AddWithValue("clave", clave);
            await preparar.ExecuteNonQueryAsync();
            var ruta = $"/api/aperturas/{id}";
            Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PutAsJsonAsync(ruta, datos)).StatusCode);
            var jwt = new JwtSecurityToken("prueba", "almacen", [
                new Claim("sub",id.ToString()), new Claim("permiso","almacen.apertura.importar"),
                new Claim("permiso","almacen.apertura.confirmar"), new Claim("permiso","almacen.kardex.leer"),
                new Claim("permiso","almacen.inventario.leer")
            ], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
            cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));

            var incorrecta = datos with { Partidas = [partida with { Conteo = 19 }, partida] };
            var revision = await cliente.PutAsJsonAsync($"/api/aperturas/{observado}", incorrecta);
            var errores = (await revision.Content.ReadFromJsonAsync<RevisionApertura>())!.Errores;
            Assert.Contains(errores, e => e.Contains("duplicada"));
            Assert.Contains(errores, e => e.Contains("conteo"));
            Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsync($"/api/aperturas/{observado}/confirmacion", null)).StatusCode);
            var valida = await cliente.PutAsJsonAsync(ruta, datos);
            Assert.Empty((await valida.Content.ReadFromJsonAsync<RevisionApertura>())!.Errores);
            Assert.Equal(HttpStatusCode.Conflict, (await cliente.PutAsJsonAsync(ruta, incorrecta)).StatusCode);

            var confirmaciones = await Task.WhenAll(cliente.PostAsync(ruta + "/confirmacion", null),
                cliente.PostAsync(ruta + "/confirmacion", null));
            Assert.All(confirmaciones, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var serie = $"/api/kardex?articulo={id}&ubicacion={id}";
            var hasta = DateTime.UtcNow.AddMinutes(1);
            var periodo = $"{serie}&desde={corte.UtcDateTime.AddSeconds(-1):O}&hasta={hasta:O}";
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            ResumenKardex kardex;
            do
            {
                kardex = (await cliente.GetFromJsonAsync<ResumenKardex>(periodo, plazo.Token))!;
                if (kardex.Movimientos.Count == 0) await Task.Delay(100, plazo.Token);
            } while (kardex.Movimientos.Count == 0);

            var movimiento = Assert.Single(kardex.Movimientos);
            Assert.Equal(0m, kardex.SaldoInicial);
            Assert.Equal(20m, kardex.Entradas);
            Assert.Equal(20m, kardex.SaldoFinal);
            var comprobante = await cliente.GetFromJsonAsync<JsonElement>($"/api/kardex/movimientos/{movimiento.Id}/comprobante");
            Assert.Equal(clave, comprobante.GetProperty("documento").GetProperty("folio").GetString());
            var siguiente = await cliente.GetFromJsonAsync<ResumenKardex>($"{serie}&desde={corte.UtcDateTime.AddSeconds(1):O}&hasta={hasta:O}");
            Assert.Empty(siguiente!.Movimientos);
            Assert.Equal(20m, siguiente.SaldoInicial);
            var inventario = await cliente.GetFromJsonAsync<Existencia[]>($"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={clave}");
            Assert.Equal(kardex.SaldoFinal, Assert.Single(inventario!).Fisico);

            // Movimientos posteriores de la misma serie: una salida y su compensación parcial.
            await using var posteriores = db.CreateCommand("""
                WITH salida AS (
                    INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,
                        referencia_tipo,referencia_id,usuario_id)
                    VALUES ('SALIDA',@id,@id,5,15,'SALIDA',@id,@id) RETURNING id
                )
                INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,
                    referencia_tipo,referencia_id,usuario_id,compensa_id)
                SELECT 'AJUSTE_POSITIVO',@id,@id,2,17,'CONTEO',@id,@id,id FROM salida;
                UPDATE almacen.existencia SET cantidad=17 WHERE articulo_id=@id;
                """);
            posteriores.Parameters.AddWithValue("id", id);
            await posteriores.ExecuteNonQueryAsync();
            do
            {
                kardex = (await cliente.GetFromJsonAsync<ResumenKardex>(periodo, plazo.Token))!;
                if (kardex.Movimientos.Count < 3) await Task.Delay(100, plazo.Token);
            } while (kardex.Movimientos.Count < 3);
            Assert.Equal(5m, kardex.Salidas);
            Assert.Equal(2m, kardex.Ajustes);
            Assert.Equal(17m, kardex.SaldoFinal);
            Assert.Equal(kardex.Movimientos[1].Id, kardex.Movimientos[2].CompensaId);
        }
        finally
        {
            await using var limpiar = db.CreateCommand("""
                DELETE FROM almacen.movimiento WHERE articulo_id=@id;
                DELETE FROM almacen.existencia WHERE articulo_id=@id;
                DELETE FROM almacen.acta_apertura WHERE id IN (@id,@observado);
                DELETE FROM almacen.articulo WHERE id=@id;
                DELETE FROM almacen.ubicacion WHERE id=@id;
                """);
            limpiar.Parameters.AddWithValue("id", id);
            limpiar.Parameters.AddWithValue("observado", observado);
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
