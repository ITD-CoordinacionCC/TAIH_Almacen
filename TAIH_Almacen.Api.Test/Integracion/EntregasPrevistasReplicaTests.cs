using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Claims;
using System.Security.Cryptography;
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

public sealed class ConReplicaV2Attribute : FactAttribute
{
    public ConReplicaV2Attribute()
    {
        if (Environment.GetEnvironmentVariable("ALMACEN_TEST_V2") != "1" ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")))
            Skip = "Requiere una base de prueba v2 con migraciones hasta 016 y su replica.";
    }
}

public class EntregasPrevistasReplicaTests
{
    [ConReplicaV2]
    public async Task RegistroIdempotenteYConsultaDesdeReplica()
    {
        var escritura = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        var lectura = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        var escrituraAplicacion = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA_APLICACION") ?? escritura;
        await using var principal = NpgsqlDataSource.Create(escritura);
        await using var replica = NpgsqlDataSource.Create(lectura);
        await using var modo = replica.CreateCommand("SELECT pg_is_in_recovery()");
        Assert.True(await modo.ExecuteScalarAsync() is true);
        var ubicacion = Guid.NewGuid();
        var recepcion = Guid.NewGuid();
        var sinConfirmar = Guid.NewGuid();
        var detalle = Guid.NewGuid();
        var detalle2 = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var operacion = Guid.NewGuid();
        var categoria = Guid.NewGuid();
        var articulo = Guid.NewGuid();
        var sufijo = Guid.NewGuid().ToString("N");
        var referencia = "TEST-" + sufijo;
        var unidad = sufijo[..10];
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = lectura,
                ["ConnectionStrings:AlmacenEscritura"] = escrituraAplicacion
            }));
            host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", options => options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave
                }));
        });
        using var cliente = fabrica.CreateClient();
        var datos = new DatosEntregaPrevista(referencia, null, DateTimeOffset.UtcNow, [new PartidaPrevista(articulo, 12.5m)]);
        try
        {
            await using var preparar = principal.CreateCommand("""
                INSERT INTO almacen.categoria (id, clave, nombre) VALUES (@categoria, @clave_categoria, 'Prueba');
                INSERT INTO almacen.unidad_medida (clave, nombre) VALUES (@unidad, 'Prueba');
                INSERT INTO almacen.articulo (id, clave, nombre, categoria_id, unidad_medida)
                VALUES (@articulo, @clave_articulo, 'Prueba', @categoria, @unidad);
                """);
            preparar.Parameters.AddWithValue("categoria", categoria);
            preparar.Parameters.AddWithValue("clave_categoria", sufijo[..20]);
            preparar.Parameters.AddWithValue("unidad", unidad);
            preparar.Parameters.AddWithValue("articulo", articulo);
            preparar.Parameters.AddWithValue("clave_articulo", sufijo[..30]);
            await preparar.ExecuteNonQueryAsync();
            Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PostAsJsonAsync("/api/entregas-previstas", datos)).StatusCode);
            var token = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.recepcion.gestionar"), new Claim(JwtRegisteredClaimNames.Sub, actor.ToString())],
                expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
            cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            Assert.Equal(HttpStatusCode.Created, (await cliente.PostAsJsonAsync("/api/entregas-previstas", datos)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync("/api/entregas-previstas", datos)).StatusCode);
            using var conflicto = await cliente.PostAsJsonAsync("/api/entregas-previstas", datos with { Partidas = [new PartidaPrevista(articulo, 13m)] });
            Assert.Equal(HttpStatusCode.Conflict, conflicto.StatusCode);
            var excepcion = (await conflicto.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("excepcionId").GetGuid();
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{excepcion}/aclaracion",
                new AclaracionEntrega(referencia,"Se conserva el pedido original","Pedido verificado"))).StatusCode);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            HttpResponseMessage respuesta;
            do
            {
                respuesta = await cliente.GetAsync("/api/entregas-previstas/" + referencia, plazo.Token);
                if (respuesta.StatusCode == HttpStatusCode.NotFound) await Task.Delay(100, plazo.Token);
            } while (respuesta.StatusCode == HttpStatusCode.NotFound);
            respuesta.EnsureSuccessStatusCode();
            var entrega = await respuesta.Content.ReadFromJsonAsync<EntregaPrevista>(cancellationToken: plazo.Token);
            Assert.NotNull(entrega);
            Assert.Equal(referencia, entrega.Referencia);
            var partida = Assert.Single(entrega.Partidas);
            Assert.Equal(articulo, partida.ArticuloId);
            Assert.Equal(12.5m, partida.CantidadPrevista);
            Assert.Equal(0m, partida.CantidadConfirmada);
            Assert.Equal(12.5m, partida.CantidadPendiente);
            await using (var crearRecepcion = principal.CreateCommand("""
                INSERT INTO almacen.ubicacion(id,almacen,clave) VALUES (@ubicacion,'CENTRAL',@ubicacion_clave);
                INSERT INTO almacen.recepcion(id,folio,origen,recibido_por,entrega_prevista_id)
                    VALUES (@recepcion,@folio,'DONACION',@actor,@entrega), (@sin_confirmar,@folio2,'DONACION',@actor,@entrega);
                INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
                    VALUES (@detalle,@recepcion,@articulo,12.5,0,'CORRECTA',@ubicacion),
                           (@detalle2,@sin_confirmar,@articulo,3,0,'CORRECTA',@ubicacion);
                SELECT almacen.validar_recepcion(@recepcion,@actor,jsonb_build_array(jsonb_build_object(
                    'detalleId',@detalle,'aceptada',9.5,'rechazada',3,'retenida',0,'motivo','Prueba','disposicion','Separado')));
                SELECT almacen.confirmar_recepcion(@recepcion,@operacion,@actor);
                SELECT almacen.confirmar_recepcion(@recepcion,@operacion,@actor);
                """))
            {
                crearRecepcion.Parameters.AddWithValue("ubicacion", ubicacion);
                crearRecepcion.Parameters.AddWithValue("ubicacion_clave", sufijo[..30]);
                crearRecepcion.Parameters.AddWithValue("recepcion", recepcion);
                crearRecepcion.Parameters.AddWithValue("sin_confirmar", sinConfirmar);
                crearRecepcion.Parameters.AddWithValue("folio", sufijo[..20]);
                crearRecepcion.Parameters.AddWithValue("folio2", "X" + sufijo[..19]);
                crearRecepcion.Parameters.AddWithValue("actor", actor);
                crearRecepcion.Parameters.AddWithValue("entrega", entrega.Id);
                crearRecepcion.Parameters.AddWithValue("detalle", detalle);
                crearRecepcion.Parameters.AddWithValue("detalle2", detalle2);
                crearRecepcion.Parameters.AddWithValue("articulo", articulo);
                crearRecepcion.Parameters.AddWithValue("operacion", operacion);
                await crearRecepcion.ExecuteNonQueryAsync();
            }
            do
            {
                entrega = await cliente.GetFromJsonAsync<EntregaPrevista>("/api/entregas-previstas/" + referencia, plazo.Token);
                if (entrega!.Partidas[0].CantidadConfirmada != 9.5m) await Task.Delay(100, plazo.Token);
            } while (entrega.Partidas[0].CantidadConfirmada != 9.5m);
            partida = Assert.Single(entrega.Partidas);
            Assert.Equal(9.5m, partida.CantidadConfirmada);
            Assert.Equal(3m, partida.CantidadPendiente);
            Assert.Equal(0m, partida.CantidadExcedente);
            Assert.Equal("PARCIAL", entrega.Estado);
            await using (var confirmarResto = principal.CreateCommand("""
                SELECT almacen.validar_recepcion(@recepcion,@actor,jsonb_build_array(jsonb_build_object(
                    'detalleId',@detalle,'aceptada',3,'rechazada',0,'retenida',0)));
                SELECT almacen.confirmar_recepcion(@recepcion,@operacion,@actor);
                """))
            {
                confirmarResto.Parameters.AddWithValue("recepcion", sinConfirmar);
                confirmarResto.Parameters.AddWithValue("actor", actor);
                confirmarResto.Parameters.AddWithValue("detalle", detalle2);
                confirmarResto.Parameters.AddWithValue("operacion", Guid.NewGuid());
                await confirmarResto.ExecuteNonQueryAsync();
            }
            do
            {
                entrega = await cliente.GetFromJsonAsync<EntregaPrevista>("/api/entregas-previstas/" + referencia, plazo.Token);
                if (entrega!.Estado != "RECIBIDA") await Task.Delay(100, plazo.Token);
            } while (entrega.Estado != "RECIBIDA");
            Assert.Equal(12.5m, Assert.Single(entrega.Partidas).CantidadConfirmada);
            Assert.Equal(0m, entrega.Partidas[0].CantidadPendiente);
        }
        finally
        {
            await using var limpiar = principal.CreateCommand("""
                BEGIN;
                -- Mismo orden que abrir_inventario: evitar inversion durante pruebas paralelas.
                LOCK TABLE almacen.existencia,almacen.movimiento,almacen.equipo_hospitalario IN ROW EXCLUSIVE MODE;
                DELETE FROM almacen.recepcion_confirmacion_movimiento WHERE recepcion_id IN (@recepcion, @sin_confirmar);
                DELETE FROM almacen.recepcion_confirmacion WHERE recepcion_id IN (@recepcion, @sin_confirmar);
                DELETE FROM almacen.movimiento WHERE referencia_id IN (@recepcion, @sin_confirmar);
                DELETE FROM almacen.existencia WHERE articulo_id = @articulo AND ubicacion_id = @ubicacion;
                DELETE FROM almacen.recepcion_detalle WHERE recepcion_id IN (@recepcion, @sin_confirmar);
                DELETE FROM almacen.recepcion WHERE id IN (@recepcion, @sin_confirmar);
                DELETE FROM almacen.ubicacion WHERE id = @ubicacion;
                DELETE FROM almacen.excepcion_entrega WHERE referencia = @referencia;
                DELETE FROM almacen.entrega_prevista_detalle WHERE entrega_id IN (SELECT id FROM almacen.entrega_prevista WHERE referencia = @referencia);
                DELETE FROM almacen.entrega_prevista WHERE referencia = @referencia;
                DELETE FROM almacen.articulo WHERE id = @articulo;
                DELETE FROM almacen.categoria WHERE id = @categoria;
                DELETE FROM almacen.unidad_medida WHERE clave = @unidad;
                COMMIT;
                """);
            limpiar.Parameters.AddWithValue("recepcion", recepcion);
            limpiar.Parameters.AddWithValue("sin_confirmar", sinConfirmar);
            limpiar.Parameters.AddWithValue("ubicacion", ubicacion);
            limpiar.Parameters.AddWithValue("referencia", referencia);
            limpiar.Parameters.AddWithValue("articulo", articulo);
            limpiar.Parameters.AddWithValue("categoria", categoria);
            limpiar.Parameters.AddWithValue("unidad", unidad);
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
