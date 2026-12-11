using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

// Cada escenario tiene claves y UUID propios. Solo se activa con la base temporal del preparador.
public sealed partial class CoberturaFlujosPendientesTests
{
    [ConIntegracionSurtimiento]
    public async Task Cu15AutorizaOchoDeDiezPersisteMotivoYRechazaAutoaprobacion()
    {
        await using var f = await Escenario.Crear();
        var pedido = await f.Pedir(10);
        f.Usuario(f.Solicitante);
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PatchAsJsonAsync($"{pedido.Ruta}/evaluacion",
            new { decision = "APROBAR", partidas = new[] { new { clave = f.Clave, cantidadAutorizada = 8, motivo = "Dos no requeridas" } } }));
        f.Usuario(f.Operador);
        await f.Esperar(HttpStatusCode.BadRequest, await f.Api.PatchAsJsonAsync($"{pedido.Ruta}/evaluacion",
            new { decision = "APROBAR", partidas = new[] { new { clave = f.Clave, cantidadAutorizada = 11, motivo = "Excede" } } }));
        await f.Aprobar(pedido, 8, "Dos no requeridas");
        Assert.Equal(8m, await f.Numero($"SELECT cantidad_autorizada FROM almacen.requisicion_detalle WHERE requisicion_id='{pedido.Id}'"));
        Assert.Equal("Dos no requeridas", await f.Valor($"SELECT detalle->'partidas'->0->>'motivo' FROM almacen.bitacora WHERE entidad_id='{pedido.Id}' AND accion='SOLICITUD_AUTORIZADA'"));
        Assert.Equal(0m, await f.Numero($"SELECT count(*) FROM almacen.salida WHERE requisicion_id='{pedido.Id}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu15RechazoYDevolucionExigenMotivoYConservanDecision()
    {
        await using var f = await Escenario.Crear();
        foreach (var decision in new[] { "RECHAZAR", "DEVOLVER" })
        {
            var pedido = await f.Pedir(10);
            await f.Esperar(HttpStatusCode.BadRequest, await f.Api.PatchAsJsonAsync($"{pedido.Ruta}/evaluacion", new { decision }));
            await f.Esperar(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync($"{pedido.Ruta}/evaluacion", new { decision, motivoGeneral = "Corregir justificacion" }));
            Assert.Equal("RECHAZADA", await f.Valor($"SELECT estado FROM almacen.requisicion_interna WHERE id='{pedido.Id}'"));
            Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.bitacora WHERE entidad_id='{pedido.Id}' AND accion='SOLICITUD_{(decision == "DEVOLVER" ? "DEVUELTA" : "RECHAZADA")}'"));
        }
    }

    [ConIntegracionSurtimiento]
    public async Task Cu17Y21DosEntregasConservanComprobantesAcusesYPendientePorArea()
    {
        await using var f = await Escenario.Crear(6);
        var pedido = await f.Pedir(10);
        await f.Aprobar(pedido, 10);
        await f.Reservar(pedido);
        var primera = await f.Despachar(pedido, 6);
        await f.Acuse(primera, 6);
        var parcial = await f.Seguimiento(pedido, j => j.GetProperty("partidas")[0].GetProperty("entregada").GetDecimal() == 6);
        Assert.Equal(4m, parcial.GetProperty("partidas")[0].GetProperty("pendiente").GetDecimal());
        await f.Sql($"UPDATE almacen.existencia SET cantidad=cantidad+4 WHERE id='{f.Existencia}'");
        await f.Reservar(pedido);
        var segunda = await f.Despachar(pedido, 4);
        await f.Acuse(segunda, 4);
        var final = await f.Seguimiento(pedido, j => j.GetProperty("partidas")[0].GetProperty("entregada").GetDecimal() == 10);
        Assert.Equal(2, final.GetProperty("comprobantes").GetArrayLength());
        var partida = final.GetProperty("partidas")[0];
        foreach (var campo in new[] { "solicitada", "aprobada", "despachada", "entregada" }) Assert.Equal(10m, partida.GetProperty(campo).GetDecimal());
        Assert.Equal(0m, partida.GetProperty("pendiente").GetDecimal());
        Assert.Equal(0m, partida.GetProperty("cancelada").GetDecimal());
        Assert.NotEqual(primera.GetProperty("folio").GetString(), segunda.GetProperty("folio").GetString());
        f.Api.DefaultRequestHeaders.Remove("X-Area");
        f.Api.DefaultRequestHeaders.Add("X-Area", Guid.NewGuid().ToString());
        await f.Esperar(HttpStatusCode.NotFound, await f.Api.GetAsync($"/api/solicitudes-insumos/{pedido.Folio}/seguimiento"));
        await f.Esperar(HttpStatusCode.NotFound, await f.Api.GetAsync($"/api/solicitudes-insumos/{pedido.Folio}/comprobantes/{primera.GetProperty("folio").GetString()}"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu20CancelarTrasDespacharSeisLiberaSoloCuatroYConservaSalida()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(10);
        await f.Aprobar(pedido, 10); await f.Reservar(pedido);
        await f.Despachar(pedido, 6);
        var cancelacion = await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync($"/api/solicitudes-insumos/{pedido.Folio}/reservas",
            new { accion = "CANCELAR", motivo = "Cirugia cancelada" }));
        Assert.Equal(4m, cancelacion.GetProperty("liberada").GetDecimal());
        Assert.Equal(14m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(0m, await f.Numero($"SELECT reservada FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
        var seguimiento = await f.Seguimiento(pedido, j => j.GetProperty("estado").GetString() == "CANCELADA");
        Assert.Equal(6m, seguimiento.GetProperty("partidas")[0].GetProperty("despachada").GetDecimal());
        Assert.Equal(4m, seguimiento.GetProperty("partidas")[0].GetProperty("cancelada").GetDecimal());
        Assert.Single(seguimiento.GetProperty("comprobantes").EnumerateArray());
    }

    [ConIntegracionSurtimiento]
    public async Task Cu20ReprogramarLiberaLoteQueVenceAntesDeLaNuevaFecha()
    {
        await using var f = await Escenario.Crear(20);
        await f.Sql($"UPDATE almacen.lote SET caducidad=CURRENT_DATE+2 WHERE id='{f.Lote}'");
        var pedido = await f.Pedir(10); await f.Aprobar(pedido, 10); await f.Reservar(pedido);
        var respuesta = await f.Json(HttpStatusCode.OK, await f.Api.PatchAsJsonAsync($"/api/solicitudes-insumos/{pedido.Folio}/reservas",
            new { accion = "REPROGRAMAR", motivo = "Cambio de fecha", nuevaFecha = DateTimeOffset.UtcNow.AddDays(4) }));
        Assert.Equal(10m, respuesta.GetProperty("liberada").GetDecimal());
        Assert.Equal(20m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(0m, await f.Numero($"SELECT reservada FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu22RepartePorUrgenciaYAntiguedadSinSuperarAutorizadoNiSaldo()
    {
        await using var f = await Escenario.Crear(20);
        var normal = await f.Pedir(8); await f.Aprobar(normal, 8);
        var urgenteAntigua = await f.Pedir(8, "URGENTE"); await f.Aprobar(urgenteAntigua, 8);
        var urgenteNueva = await f.Pedir(8, "URGENTE"); await f.Aprobar(urgenteNueva, 8);
        await f.Sql($"UPDATE almacen.requisicion_interna SET solicitado_en=now()-interval '1 day' WHERE id='{urgenteAntigua.Id}'");
        var r = await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/solicitudes-insumos/repartos", new { articuloId = f.Articulo, justificacion = "Prioridad de guardia" }));
        var filas = r.EnumerateArray().ToArray();
        Assert.Equal(new[] { urgenteAntigua.Folio, urgenteNueva.Folio, normal.Folio }, filas.Select(x => x.GetProperty("folio").GetString()));
        Assert.Equal(new[] { 8m, 8m, 4m }, filas.Select(x => x.GetProperty("asignada").GetDecimal()));
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/solicitudes-insumos/repartos", new { articuloId = f.Articulo, justificacion = "Reevaluacion" }));
        Assert.Equal(20m, await f.Numero($"SELECT reservada FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
        Assert.Equal(0m, await f.Numero($"SELECT disponible FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu23ReintegroCuarentenaYMermaRespetanLoEntregadoYNoReintegranMaterialAbierto()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(10); await f.Aprobar(pedido, 10); await f.Reservar(pedido);
        var salida = await f.Despachar(pedido, 10);
        var detalle = (Guid)(await f.Valor($"SELECT id FROM almacen.salida_detalle WHERE salida_id='{salida.GetProperty("salidaId").GetGuid()}'"))!;
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync("/api/devoluciones-internas",
            new { operacionId = Guid.NewGuid(), partidaSalidaId = detalle, cantidad = 2, condicion = "ABIERTO", motivo = "Sobrante", resolucion = "REINTEGRO" }));
        foreach (var resolucion in new[] { "REINTEGRO", "CUARENTENA", "MERMA" })
        {
            var body = new { operacionId = Guid.NewGuid(), partidaSalidaId = detalle, cantidad = 2, condicion = "SELLADO", motivo = "Sobrante", resolucion };
            await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/devoluciones-internas", body));
        }
        Assert.Equal(14m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(2m, await f.Numero($"SELECT cuarentena FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync("/api/devoluciones-internas",
            new { operacionId = Guid.NewGuid(), partidaSalidaId = detalle, cantidad = 5, condicion = "SELLADO", motivo = "Exceso", resolucion = "REINTEGRO" }));
        Assert.Equal(3m, await f.Numero($"SELECT count(*) FROM almacen.devolucion_area WHERE articulo_id='{f.Articulo}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu23ReintentoIdenticoDevuelveResultadoOriginalSinAcreditarDosVeces()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(10); await f.Aprobar(pedido, 10); await f.Reservar(pedido);
        var salida = await f.Despachar(pedido, 10);
        var detalle = (Guid)(await f.Valor($"SELECT id FROM almacen.salida_detalle WHERE salida_id='{salida.GetProperty("salidaId").GetGuid()}'"))!;
        var cuerpo = new { operacionId = Guid.NewGuid(), partidaSalidaId = detalle, cantidad = 2, condicion = "SELLADO", motivo = "Sobrante", resolucion = "REINTEGRO" };
        var primera = await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/devoluciones-internas", cuerpo));
        using var respuesta = await f.Api.PostAsJsonAsync("/api/devoluciones-internas", cuerpo);
        // Comprobar primero la consistencia de saldo aun si el contrato de reintento falla.
        Assert.Equal(12m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.devolucion_area WHERE id='{cuerpo.operacionId}'"));
        var repetida = await f.Json(HttpStatusCode.OK, respuesta);
        Assert.Equal(primera.Deserialize<DevolucionInternaResultado>(JsonSerializerOptions.Web),
            repetida.Deserialize<DevolucionInternaResultado>(JsonSerializerOptions.Web));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu24TransferenciaDescuentaOrigenUnaVezYNoAcreditaDestinoAntesDeRecibir()
    {
        await using var f = await Escenario.Crear(20);
        var destino = Guid.NewGuid();
        await f.Sql($"INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{destino}','{destino.ToString("N")[..24]}','SUBALMACEN')");
        var id = Guid.NewGuid();
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/transferencias-internas",
            new { operacionId = id, origenId = f.Ubicacion, destinoId = destino, vigenteHasta = DateTimeOffset.UtcNow.AddHours(1), partidas = new[] { new { existenciaId = f.Existencia, cantidad = 8 } } }));
        for (var n = 0; n < 2; n++) await f.Json(HttpStatusCode.OK, await f.Api.PostAsync($"/api/transferencias-internas/{id}/despacho", null));
        Assert.Equal(12m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(0m, await f.Numero($"SELECT coalesce(sum(cantidad),0) FROM almacen.existencia WHERE ubicacion_id='{destino}' AND articulo_id='{f.Articulo}'"));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.movimiento WHERE referencia_id='{id}'"));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id='{id}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu01ClaveInactivaPermaneceEnHistoricoPeroNoAdmiteNuevaSolicitud()
    {
        await using var f = await Escenario.Crear();
        var pedido = await f.Pedir(10);
        await f.Sql($"UPDATE almacen.articulo SET activo=false WHERE id='{f.Articulo}'");
        f.Usuario(f.Solicitante);
        await f.Esperar(HttpStatusCode.UnprocessableEntity, await f.Api.PostAsJsonAsync("/api/solicitudes-insumos",
            new { borradorId = Guid.NewGuid(), areaSolicitanteId = f.Area, moduloOrigen = "QX", prioridad = "NORMAL", partidas = new[] { new { clave = f.Clave, cantidad = 1 } } }));
        f.Usuario(f.Operador);
        var historico = await f.Seguimiento(pedido, _ => true);
        Assert.Equal(f.Clave, historico.GetProperty("partidas")[0].GetProperty("clave").GetString());
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02AltaConsultaYClaveDuplicadaDeUbicacion()
    {
        await using var f = await Escenario.Crear();
        var clave = "Z-" + Guid.NewGuid().ToString("N")[..20];
        var cuerpo = new { almacen = "CENTRAL", clave, descripcion = "Zona de prueba", condicion = "AMBIENTE" };
        await f.Json(HttpStatusCode.Created, await f.Api.PostAsJsonAsync("/api/ubicaciones", cuerpo));
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync("/api/ubicaciones", cuerpo));
        var lista = await f.Eventualmente("/api/ubicaciones?almacen=CENTRAL", j => j.EnumerateArray().Any(x => x.GetProperty("clave").GetString() == clave));
        Assert.Single(lista.EnumerateArray(), x => x.GetProperty("clave").GetString() == clave);
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02NoPermiteInhabilitarUbicacionConSaldo()
    {
        await using var f = await Escenario.Crear();
        // No hay endpoint de inactivacion: comprobar si la persistencia protege el criterio.
        await using var escritor = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        await using var desactivar = escritor.CreateCommand("UPDATE almacen.ubicacion SET activo=false WHERE id=@id");
        desactivar.Parameters.AddWithValue("id", f.Ubicacion);
        await Assert.ThrowsAsync<PostgresException>(() => desactivar.ExecuteNonQueryAsync());
        Assert.Equal(true, await f.Valor($"SELECT activo FROM almacen.ubicacion WHERE id='{f.Ubicacion}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu10CuarentenaPosteriorAReservaImpideDespachoPorHttp()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(8); await f.Aprobar(pedido, 8); await f.Reservar(pedido);
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/cuarentenas",
            new { operacionId = Guid.NewGuid(), existenciaId = f.Existencia, cantidad = 20, motivo = "Retencion", evidencia = "ACTA" }));
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync($"{pedido.Ruta}/salidas",
            new { operacionId = Guid.NewGuid(), lineas = new[] { new { existenciaId = f.Existencia, cantidad = 8 } } }));
        Assert.Equal(20m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu11LoteVencidoImpideDespachoAunqueNoSeEjecuteLaAlerta()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(8); await f.Aprobar(pedido, 8); await f.Reservar(pedido);
        await f.Sql($"UPDATE almacen.lote SET caducidad=almacen.fecha_operativa()-1 WHERE id='{f.Lote}'");
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync($"{pedido.Ruta}/salidas",
            new { operacionId = Guid.NewGuid(), lineas = new[] { new { existenciaId = f.Existencia, cantidad = 8 } } }));
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsync("/api/caducidades/evaluaciones", null));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.alerta_inventario WHERE lote_id='{f.Lote}' AND tipo='CADUCADO'"));
        Assert.Equal(20m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu11VigilanciaAutomaticaGeneraAlertaAlIniciarElServicio()
    {
        await using var f = await Escenario.Crear();
        await f.Sql($"UPDATE almacen.lote SET caducidad=almacen.fecha_operativa()-1 WHERE id='{f.Lote}'");
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR"),
                ["Caducidades:EvaluacionAutomatica"] = "true"
            })).ConfigureServices(services => services.AddHostedService<TAIH_Almacen.Api.VigilanciaCaducidades>()));
        using var cliente = app.CreateClient();
        decimal alertas = 0;
        for (var n = 0; n < 50; n++)
        {
            alertas = await f.Numero($"SELECT count(*) FROM almacen.alerta_inventario WHERE lote_id='{f.Lote}' AND tipo='CADUCADO'");
            if (alertas == 1) break;
            await Task.Delay(100);
        }
        Assert.Equal(1m, alertas);
    }

    [ConIntegracionSurtimiento]
    public async Task Cu30MermaVinculadaAlConteoNoDuplicaElAjusteFinal()
    {
        await using var f = await Escenario.Crear(20);
        var conteo = Guid.NewGuid(); var captura = Guid.NewGuid(); var investigacion = Guid.NewGuid();
        var segundo = Guid.NewGuid(); var merma = Guid.NewGuid(); var autorizador = Guid.NewGuid();
        await f.Sql($"""
            SELECT almacen.planificar_inventario('{conteo}','{conteo.ToString("N")[..20]}','SELECTIVO',CURRENT_DATE,'{f.Operador}',
              ARRAY['{f.Ubicacion}'::uuid],ARRAY['{f.Articulo}'::uuid],ARRAY['{f.Operador}'::uuid,'{segundo}'::uuid],'{f.Operador}');
            SELECT almacen.abrir_inventario('{conteo}','{f.Operador}');
            SELECT almacen.capturar_inventario('{conteo}','{captura}',
              jsonb_build_object('tipo','MATERIAL','ubicacionId','{f.Ubicacion}','articuloId','{f.Articulo}','loteId','{f.Lote}','cantidad',17),'{f.Operador}');
            SELECT almacen.gestionar_investigacion('{investigacion}','ORDENAR',
              jsonb_build_object('capturaId','{captura}','contadorId','{segundo}','motivo','Faltan tres'),'{f.Operador}');
            SELECT almacen.gestionar_investigacion('{investigacion}','RECONTAR',jsonb_build_object('cantidad',17,'evidencia','RECONTEO'),'{segundo}');
            SELECT almacen.gestionar_investigacion('{investigacion}','RESOLVER',
              jsonb_build_object('causa','Faltante','propuesta','Ajuste de tres','evidencia','ACTA','autoridad','Control'),'{f.Operador}');
            """);
        var detalle = (Guid)(await f.Valor($"SELECT id FROM almacen.conteo_detalle WHERE conteo_id='{conteo}'"))!;
        var reporte = new { operacionId = merma, existenciaId = f.Existencia, conteoDetalleId = detalle, cantidad = 3, causa = "EXTRAVIO", observacion = "Perdida detectada en conteo" };
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/mermas", reporte));
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/mermas", reporte));
        Assert.Equal(20m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        f.Usuario(autorizador);
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/mermas/{merma}/autorizacion", new { evidencia = "DICTAMEN" }));
        Assert.Equal(20m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        var cierre = new { operacionId = Guid.NewGuid(), evidencia = "CIERRE", destinatario = "Control", partidas = new[] {
            new { capturaId = captura, detalleId = detalle, investigacionId = investigacion, saldoEsperado = 20, cantidadAprobada = 17, justificacion = "Perdida de tres", evidencia = "ACTA" } } };
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/inventarios-fisicos/{conteo}/cierre", cierre));
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/inventarios-fisicos/{conteo}/cierre", cierre));
        Assert.Equal(17m, await f.Numero($"SELECT cantidad FROM almacen.existencia WHERE id='{f.Existencia}'"));
        Assert.Equal(1m, await f.Numero($"SELECT count(*) FROM almacen.movimiento WHERE referencia_id IN ('{conteo}','{merma}') AND tipo IN ('MERMA','AJUSTE_NEGATIVO')"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu32RetiroDistingueDestinosLocalizadoUtilizadoRecuperadoYPendiente()
    {
        await using var f = await Escenario.Crear(20);
        var pedido = await f.Pedir(10); await f.Aprobar(pedido, 10); await f.Reservar(pedido);
        var salida = await f.Despachar(pedido, 10);
        var detalle = (Guid)(await f.Valor($"SELECT id FROM almacen.salida_detalle WHERE salida_id='{salida.GetProperty("salidaId").GetGuid()}'"))!;
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/lotes/{f.Lote}/retiro", new { motivo = "Alerta documentada" }));
        var confirmacion = new { partidaSalidaId = detalle, localizada = 4, utilizada = 6, evidencia = "Respuesta del area" };
        var estado = await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/lotes/{f.Lote}/retiro/confirmaciones", confirmacion));
        var destino = estado.GetProperty("destinos")[0];
        Assert.Equal(10m, destino.GetProperty("enviada").GetDecimal());
        Assert.Equal(4m, destino.GetProperty("localizada").GetDecimal());
        Assert.Equal(6m, destino.GetProperty("utilizada").GetDecimal());
        Assert.Equal(0m, destino.GetProperty("recuperada").GetDecimal());
        Assert.Equal(4m, destino.GetProperty("pendiente").GetDecimal());
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync($"/api/lotes/{f.Lote}/retiro/cierre", new { evidencia = "Aun pendiente" }));
        await f.Esperar(HttpStatusCode.Conflict, await f.Api.PostAsJsonAsync($"/api/lotes/{f.Lote}/retiro/confirmaciones",
            new { partidaSalidaId = detalle, localizada = 5, utilizada = 6, evidencia = "Supera entregadas" }));
        // Registrar recuperacion sin aumentar disponible: resolucion MERMA de devolucion.
        await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync("/api/devoluciones-internas", new
        { operacionId = Guid.NewGuid(), partidaSalidaId = detalle, cantidad = 4, condicion = "DANADO", motivo = "Retiro de lote", resolucion = "MERMA" }));
        estado = await f.Json(HttpStatusCode.OK, await f.Api.GetAsync($"/api/lotes/{f.Lote}/retiro"));
        destino = estado.GetProperty("destinos")[0];
        Assert.Equal(4m, destino.GetProperty("recuperada").GetDecimal());
        Assert.Equal(0m, destino.GetProperty("pendiente").GetDecimal());
        var cerrado = await f.Json(HttpStatusCode.OK, await f.Api.PostAsJsonAsync($"/api/lotes/{f.Lote}/retiro/cierre", new { evidencia = "Recuperacion y uso documentados" }));
        Assert.Equal("CERRADO", cerrado.GetProperty("estado").GetString());
        Assert.Equal(0m, await f.Numero($"SELECT disponible FROM almacen.v_existencia_disponible WHERE id='{f.Existencia}'"));
    }

    private sealed record Pedido(Guid Id, string Folio) { public string Ruta => $"/api/solicitudes-insumos/{Id}"; }

    private sealed class Escenario : IAsyncDisposable
    {
        public Guid Articulo { get; } = Guid.NewGuid();
        public Guid Lote { get; } = Guid.NewGuid();
        public Guid Ubicacion { get; } = Guid.NewGuid();
        public Guid Existencia { get; } = Guid.NewGuid();
        public Guid Area { get; } = Guid.NewGuid();
        public Guid Solicitante { get; } = Guid.NewGuid();
        public Guid Operador { get; } = Guid.NewGuid();
        public string Clave => "COB-" + Articulo.ToString("N")[..20];
        private readonly NpgsqlDataSource db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        private readonly WebApplicationFactory<Program> app;
        public HttpClient Api { get; }
        private Escenario()
        {
            app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                    ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR"),
                    ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA"
                }));
                host.ConfigureServices(services => services.AddAuthentication(o =>
                {
                    o.DefaultAuthenticateScheme = "Cobertura"; o.DefaultChallengeScheme = "Cobertura";
                }).AddScheme<AuthenticationSchemeOptions, IdentidadCobertura>("Cobertura", _ => { }));
            });
            Api = app.CreateClient(); Usuario(Operador);
            Api.DefaultRequestHeaders.Add("X-Area", Area.ToString());
        }
        public static async Task<Escenario> Crear(int saldo = 20)
        {
            var f = new Escenario();
            await f.Sql($"""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES('{f.Area}','{f.Area.ToString("N")[..20]}','Cobertura','QX');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
                  SELECT '{f.Articulo}','{f.Clave}','Cobertura',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{f.Ubicacion}','{f.Clave}','CENTRAL');
                INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES('{f.Lote}','{f.Articulo}','LOTE-COB',CURRENT_DATE+365);
                INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES('{f.Existencia}','{f.Articulo}','{f.Lote}','{f.Ubicacion}',{saldo});
                INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
                  VALUES('ENTRADA','{f.Articulo}','{f.Lote}','{f.Ubicacion}',{saldo},{saldo},'PRUEBA','{f.Existencia}','{f.Operador}');
                """);
            return f;
        }
        public void Usuario(Guid id) { Api.DefaultRequestHeaders.Remove("X-Usuario"); Api.DefaultRequestHeaders.Add("X-Usuario", id.ToString()); }
        public async Task Sql(string sql) { await using var c = db.CreateCommand(sql); await c.ExecuteNonQueryAsync(); }
        public async Task<object?> Valor(string sql) { await using var c = db.CreateCommand(sql); return await c.ExecuteScalarAsync(); }
        public async Task<decimal> Numero(string sql) => Convert.ToDecimal(await Valor(sql));
        public async Task Esperar(HttpStatusCode estado, HttpResponseMessage r)
        {
            using (r) Assert.True(r.StatusCode == estado, $"Esperado {(int)estado}, recibido {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        }
        public async Task<JsonElement> Json(HttpStatusCode estado, HttpResponseMessage r)
        {
            using (r)
            {
                var text = await r.Content.ReadAsStringAsync();
                Assert.True(r.StatusCode == estado, $"Esperado {(int)estado}, recibido {(int)r.StatusCode}: {text}");
                return JsonDocument.Parse(text).RootElement.Clone();
            }
        }
        public async Task<Pedido> Pedir(int cantidad, string prioridad = "NORMAL")
        {
            Usuario(Solicitante);
            var j = await Json(HttpStatusCode.Created, await Api.PostAsJsonAsync("/api/solicitudes-insumos", new
            {
                borradorId = Guid.NewGuid(), areaSolicitanteId = Area, moduloOrigen = "QX", prioridad,
                partidas = new[] { new { clave = Clave, cantidad } }
            }));
            Usuario(Operador); return new(j.GetProperty("id").GetGuid(), j.GetProperty("folio").GetString()!);
        }
        public async Task Aprobar(Pedido p, int cantidad, string? motivo = null) =>
            await Esperar(HttpStatusCode.OK, await Api.PatchAsJsonAsync($"{p.Ruta}/evaluacion", new
            {
                decision = "APROBAR", partidas = new[] { new { clave = Clave, cantidadAutorizada = cantidad, motivo } }
            }));
        public async Task Reservar(Pedido p) => await Esperar(HttpStatusCode.OK, await Api.PostAsync($"{p.Ruta}/reservas", null));
        public async Task<JsonElement> Despachar(Pedido p, int cantidad) => await Json(HttpStatusCode.OK, await Api.PostAsJsonAsync($"{p.Ruta}/salidas", new
        {
            operacionId = Guid.NewGuid(), lineas = new[] { new { existenciaId = Existencia, cantidad } }
        }));
        public async Task Acuse(JsonElement salida, int cantidad)
        {
            var id = salida.GetProperty("salidaId").GetGuid();
            var detalle = (Guid)(await Valor($"SELECT id FROM almacen.salida_detalle WHERE salida_id='{id}'"))!;
            await Esperar(HttpStatusCode.OK, await Api.PostAsJsonAsync($"/api/salidas/{salida.GetProperty("folio").GetString()}/acuse", new
            {
                partidas = new[] { new { partidaSalidaId = detalle, aceptada = cantidad, rechazada = 0 } }
            }));
        }
        public Task<JsonElement> Seguimiento(Pedido p, Func<JsonElement, bool> cumple) => Eventualmente($"/api/solicitudes-insumos/{p.Folio}/seguimiento", cumple);
        public async Task<JsonElement> Eventualmente(string ruta, Func<JsonElement, bool> cumple)
        {
            for (var i = 0; i < 50; i++)
            {
                using var r = await Api.GetAsync(ruta);
                if (r.IsSuccessStatusCode)
                {
                    var j = (await r.Content.ReadFromJsonAsync<JsonElement>()).Clone();
                    if (cumple(j)) return j;
                }
                else if (r.StatusCode != HttpStatusCode.NotFound) Assert.Fail($"{ruta}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
                await Task.Delay(100);
            }
            Assert.Fail($"La replica no reflejo el resultado esperado: {ruta}"); return default;
        }
        public async ValueTask DisposeAsync() { Api.Dispose(); await app.DisposeAsync(); await db.DisposeAsync(); }
    }

    public sealed class IdentidadCobertura(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var permisos = new[] { "solicitudes.crear", "solicitudes.autorizar", "solicitudes.reservar", "solicitudes.despachar",
                "solicitudes.seguimiento", "solicitudes.recibir", "solicitudes.priorizar", "solicitudes.devolver", "transferencias.autorizar",
                "transferencias.despachar", "ubicaciones.gestionar", "cuarentena.gestionar", "caducidad.evaluar", "inventario.leer",
                "lotes.retirar", "mermas.reportar", "mermas.autorizar", "mermas.disponer", "disponibilidad.leer", "inventario.autorizar" };
            var claims = permisos.Where(p => p != "ubicaciones.gestionar" || !Request.Headers.ContainsKey("X-Sin-Ubicaciones"))
                .Select(p => new Claim("permiso", "almacen." + p)).ToList();
            claims.Add(new(ClaimTypes.NameIdentifier, Request.Headers["X-Usuario"].ToString()));
            claims.Add(new("area_id", Request.Headers["X-Area"].ToString()));
            if(Request.Headers.ContainsKey("X-Seguimiento-Global"))
                claims.Add(new("permiso","almacen.solicitudes.seguimiento.global"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
