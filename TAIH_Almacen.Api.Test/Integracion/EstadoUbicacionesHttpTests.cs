using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CoberturaFlujosPendientesTests
{
    [ConIntegracionSurtimiento]
    public async Task Cu02CambioDeEstadoExigePermisoMotivoYUbicacionExistente()
    {
        await using var f = await Escenario.Crear();
        var ruta = $"/api/ubicaciones/{f.Ubicacion}/estado";
        f.Api.DefaultRequestHeaders.Add("X-Sin-Ubicaciones", "1");
        await f.Esperar(HttpStatusCode.Forbidden, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = "Cierre" }));
        f.Api.DefaultRequestHeaders.Remove("X-Sin-Ubicaciones");
        await f.Esperar(HttpStatusCode.BadRequest, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = " " }));
        await f.Esperar(HttpStatusCode.BadRequest, await f.Api.PatchAsJsonAsync(ruta, new { motivo = "Falta estado" }));
        await f.Esperar(HttpStatusCode.NotFound, await f.Api.PatchAsJsonAsync($"/api/ubicaciones/{Guid.NewGuid()}/estado", new { activo = false, motivo = "Cierre" }));
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = "Tiene saldo" }));
        Assert.Equal(true, await f.Valor($"SELECT activo FROM almacen.ubicacion WHERE id='{f.Ubicacion}'"));
        Assert.Equal(0m, await f.Numero($"SELECT count(*) FROM almacen.bitacora WHERE entidad='ubicacion' AND entidad_id='{f.Ubicacion}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02UbicacionVaciaSeInactivaSinBorrarHistoricoYReintentoNoDuplicaAuditoria()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
        var ruta = $"/api/ubicaciones/{f.Ubicacion}/estado";
        var cuerpo = new { activo = false, motivo = "Zona fuera de servicio" };
        var cambio = await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, cuerpo));
        Assert.True(cambio.GetProperty("modificado").GetBoolean());
        var repetido = await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, cuerpo));
        Assert.False(repetido.GetProperty("modificado").GetBoolean());
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.bitacora WHERE entidad='ubicacion' AND entidad_id='{f.Ubicacion}' AND accion='UBICACION_INACTIVADA'"));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.movimiento WHERE ubicacion_id='{f.Ubicacion}'"));
        await f.Eventualmente("/api/ubicaciones?almacen=CENTRAL", j => j.EnumerateArray().Any(x =>
            x.GetProperty("id").GetGuid() == f.Ubicacion && !x.GetProperty("activo").GetBoolean()));
        // Ni SQL directo con escritor puede acreditar saldo en una ubicacion inactiva.
        await using var escritor = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        await using var acreditar = escritor.CreateCommand("UPDATE almacen.existencia SET cantidad=1 WHERE id=@id");
        acreditar.Parameters.AddWithValue("id", f.Existencia);
        var error = await Assert.ThrowsAsync<PostgresException>(() => acreditar.ExecuteNonQueryAsync());
        Assert.Equal("P0001", error.SqlState);
        await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, new { activo = true, motivo = "Zona rehabilitada" }));
        await acreditar.ExecuteNonQueryAsync();
        Assert.Equal(1m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02ConteoProgramadoBloqueaInactivacionHastaCancelarLaTarea()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
        var conteo = Guid.NewGuid();
        await f.Sql($"""
            SELECT almacen.planificar_inventario('{conteo}','{conteo.ToString("N")[..20]}','SELECTIVO',CURRENT_DATE,'{f.Operador}',
              ARRAY['{f.Ubicacion}'::uuid],ARRAY['{f.Articulo}'::uuid],ARRAY['{f.Operador}'::uuid],'{f.Operador}');
            """);
        var ruta = $"/api/ubicaciones/{f.Ubicacion}/estado";
        var cuerpo = new { activo = false, motivo = "Cerrar zona" };
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PatchAsJsonAsync(ruta, cuerpo));
        await f.Sql($"UPDATE almacen.conteo_fisico SET estado='CANCELADO' WHERE id='{conteo}'");
        await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, cuerpo));
        // Reabrir la tarea no puede eludir la inactivacion ya confirmada.
        var error = await Assert.ThrowsAsync<PostgresException>(() => f.Sql($"UPDATE almacen.conteo_fisico SET estado='PROGRAMADO' WHERE id='{conteo}'"));
        Assert.Equal("P0001", error.SqlState);
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02RecepcionPendienteBloqueaZonaAunqueTodaviaNoTengaSaldo()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
        var recepcion = Guid.NewGuid();
        await f.Sql($"""
            INSERT INTO almacen.recepcion(id,folio,origen,recibido_por) VALUES('{recepcion}','{recepcion.ToString("N")[..20]}','DONACION','{f.Operador}');
            INSERT INTO almacen.recepcion_detalle(recepcion_id,articulo_id,lote,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
              VALUES('{recepcion}','{f.Articulo}','LOTE-COB',2,0,'CORRECTA','{f.Ubicacion}');
            """);
        var ruta = $"/api/ubicaciones/{f.Ubicacion}/estado";
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = "Recepcion pendiente" }));
        await f.Sql($"UPDATE almacen.recepcion SET estado='RECHAZADA' WHERE id='{recepcion}'");
        await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = "Recepcion resuelta" }));
        await Assert.ThrowsAsync<PostgresException>(() => f.Sql($"UPDATE almacen.recepcion SET estado='EN_VERIFICACION' WHERE id='{recepcion}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02AcreditacionConcurrenteImpideInactivarDespuesDeConfirmarElSaldo()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
        await using var escritor = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        await using var cn = await escritor.OpenConnectionAsync();
        await using var tx = await cn.BeginTransactionAsync();
        await using var alta = new NpgsqlCommand("UPDATE almacen.existencia SET cantidad=5 WHERE id=@id", cn, tx);
        alta.Parameters.AddWithValue("id", f.Existencia);
        await alta.ExecuteNonQueryAsync(); // Mantiene el bloqueo compartido de la ubicacion.
        var inactivar = f.Api.PatchAsJsonAsync($"/api/ubicaciones/{f.Ubicacion}/estado", new { activo = false, motivo = "Competencia" });
        await EsperarBloqueo(f, "cambiar_estado_ubicacion");
        Assert.False(inactivar.IsCompleted);
        await tx.CommitAsync();
        await f.Esperar(HttpStatusCode.Conflict, await inactivar);
        Assert.Equal(true, await f.Valor($"SELECT activo FROM almacen.ubicacion WHERE id='{f.Ubicacion}'"));
        Assert.Equal(5m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02EquipoMermaYTransferenciaPendientesImpidenInactivarZonaVacia()
    {
        foreach (var tipo in new[] { "EQUIPO", "MERMA", "TRANSFERENCIA" })
        {
            await using var f = await Escenario.Crear();
            await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
            var id = Guid.NewGuid();
            string resolver;
            if (tipo == "EQUIPO")
            {
                await f.Sql($"""
                    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
                      SELECT '{id}','EQ-{id.ToString("N")[..20]}','Equipo CU02',id,'PZA','EQUIPO' FROM almacen.categoria WHERE clave='EQUIPO';
                    INSERT INTO almacen.equipo_hospitalario(id,articulo_id,numero_inventario,ubicacion_id)
                      VALUES('{id}','{id}','{id}','{f.Ubicacion}');
                    """);
                resolver = $"UPDATE almacen.equipo_hospitalario SET estado_custodia='BAJA' WHERE id='{id}'";
            }
            else if (tipo == "MERMA")
            {
                await f.Sql($"""
                    INSERT INTO almacen.merma(id,folio,articulo_id,lote_id,ubicacion_id,cantidad,motivo,reportado_por)
                      VALUES('{id}','{id.ToString("N")[..20]}','{f.Articulo}','{f.Lote}','{f.Ubicacion}',1,'DANO','{f.Operador}');
                    """);
                resolver = $"UPDATE almacen.merma SET autorizado_por='{Guid.NewGuid()}',disposicion_final='DESTRUCCION' WHERE id='{id}'";
            }
            else
            {
                var destino = Guid.NewGuid();
                await f.Sql($"INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{destino}','{destino.ToString("N")[..20]}','SUBALMACEN')");
                await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/transferencias-internas", new
                {
                    operacionId = id, origenId = f.Ubicacion, destinoId = destino, vigenteHasta = DateTimeOffset.UtcNow.AddHours(1),
                    partidas = new[] { new { existenciaId = f.Existencia, cantidad = 1 } }
                }));
                resolver = $"UPDATE almacen.transferencia SET estado='CANCELADA' WHERE id='{id}'";
            }
            var ruta = $"/api/ubicaciones/{f.Ubicacion}/estado";
            await f.Esperar(HttpStatusCode.Conflict, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = tipo }));
            await f.Sql(resolver);
            await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync(ruta, new { activo = false, motivo = "Tarea resuelta" }));
        }
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02InactivacionConcurrenteImpideAcreditarSaldoDespuesDeConfirmarElEstado()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}'");
        await using var escritor = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        await using var cn = await escritor.OpenConnectionAsync();
        await using var tx = await cn.BeginTransactionAsync();
        await using var desactivar = new NpgsqlCommand($"SELECT * FROM almacen.cambiar_estado_ubicacion('{f.Ubicacion}',false,'Cierre','{f.Operador}')", cn, tx);
        await desactivar.ExecuteNonQueryAsync();
        await using var alta = escritor.CreateCommand($"UPDATE almacen.existencia SET cantidad=5 WHERE id='{f.Existencia}'");
        var acreditar = alta.ExecuteNonQueryAsync();
        await EsperarBloqueo(f, "UPDATE almacen.existencia SET cantidad=5");
        Assert.False(acreditar.IsCompleted);
        await tx.CommitAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(async () => await acreditar);
        Assert.Equal("P0001", error.SqlState);
        Assert.Equal(false, await f.Valor($"SELECT activo FROM almacen.ubicacion WHERE id='{f.Ubicacion}'"));
        Assert.Equal(0m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
    }

    private static async Task EsperarBloqueo(Escenario f, string fragmento)
    {
        for (var intento = 0; intento < 100; intento++)
        {
            if (await f.Numero($"SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE '%{fragmento}%'") > 0)
                return;
            await Task.Delay(20);
        }
        Assert.Fail("No se observo la contencion esperada sobre la ubicacion.");
    }
}
