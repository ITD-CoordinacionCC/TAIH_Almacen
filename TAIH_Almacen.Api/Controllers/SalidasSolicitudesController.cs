using System.Security.Claims;
using MediatR;
using Npgsql;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosConfirmacionSalida(Guid OperacionId, IReadOnlyList<LineaDespacho>? Lineas);

[ApiController]
[Authorize(Policy = "ConfirmarSalida")]
[Route("api/solicitudes-insumos")]
public sealed class SalidasSolicitudesController(ISender mediador) : ControllerBase
{
    [HttpGet("{solicitudId:guid}/salidas/preparacion")]
    public async Task<IActionResult> Preparar(Guid solicitudId,
        [FromKeyedServices("principal")] NpgsqlDataSource principal, CancellationToken ct)
    {
        await using var comando = principal.CreateCommand("""
            SELECT e.id, a.nombre, u.clave, l.lote, l.caducidad, p.id, p.clave,
                   COALESCE(d.unidades_por_empaque_solicitado, p.unidades_base, 1),
                   LEAST(SUM(r.cantidad), d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada)
            FROM almacen.requisicion_interna q
            JOIN almacen.requisicion_detalle d ON d.requisicion_id = q.id
            JOIN almacen.reserva_inventario r ON r.requisicion_detalle_id = d.id
            JOIN almacen.existencia e ON e.id = r.existencia_id
            JOIN almacen.articulo a ON a.id = e.articulo_id
            JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
            LEFT JOIN almacen.lote l ON l.id = e.lote_id
            LEFT JOIN almacen.presentacion_articulo p
                ON p.articulo_id = a.id AND p.clave = d.clave_presentacion_solicitada
            WHERE q.id = @solicitud AND q.estado IN ('AUTORIZADA', 'EN_SURTIDO', 'SURTIDA_PARCIAL')
              AND r.estado = 'ACTIVA' AND (r.vence_en IS NULL OR r.vence_en > now())
              AND a.activo AND u.activo AND u.almacen = 'CENTRAL'
              AND (NOT a.controla_caducidad OR l.caducidad > CURRENT_DATE)
              AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
              AND (d.clave_presentacion_solicitada IS NULL OR p.id IS NOT NULL)
            GROUP BY e.id, a.nombre, u.clave, l.lote, l.caducidad, p.id, d.id
            ORDER BY a.nombre, l.caducidad NULLS LAST, u.clave, e.id
            """);
        comando.Parameters.AddWithValue("solicitud", solicitudId);

        var partidas = new List<object>();
        await using var lector = await comando.ExecuteReaderAsync(ct);
        while (await lector.ReadAsync(ct))
        {
            var presentacionId = lector.IsDBNull(5) ? (Guid?)null : lector.GetGuid(5);
            var cantidadBase = lector.GetDecimal(8);
            var maximo = presentacionId.HasValue
                ? decimal.Floor(cantidadBase / lector.GetDecimal(7))
                : cantidadBase;
            if (maximo > 0)
                partidas.Add(new
                {
                    existenciaId = lector.GetGuid(0),
                    articulo = lector.GetString(1),
                    ubicacion = lector.GetString(2),
                    lote = lector.IsDBNull(3) ? null : lector.GetString(3),
                    caducidad = lector.IsDBNull(4) ? (DateOnly?)null : lector.GetFieldValue<DateOnly>(4),
                    presentacionId,
                    presentacion = lector.IsDBNull(6) ? null : lector.GetString(6),
                    maximo
                });
        }

        return Ok(partidas);
    }

    [HttpPost("{solicitudId:guid}/salidas")]
    public async Task<IActionResult> Confirmar(Guid solicitudId, DatosConfirmacionSalida datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        if (datos.OperacionId == Guid.Empty || datos.Lineas is not { Count: > 0 } lineas ||
            lineas.Any(l => l is null || l.ExistenciaId == Guid.Empty || l.Cantidad <= 0 ||
                            l.Cantidad > 9999999999.99m || decimal.Round(l.Cantidad, 2) != l.Cantidad || l.PresentacionId == Guid.Empty ||
                            (l.PresentacionId.HasValue && decimal.Truncate(l.Cantidad) != l.Cantidad)) ||
            lineas.Select(l => l.ExistenciaId).Distinct().Count() != lineas.Count)
            return BadRequest(new { mensaje = "Indica una operacion y cantidades validas sin existencias repetidas." });

        try
        {
            var resultado = await mediador.Send(
                new ConfirmarSalidaSolicitud(solicitudId, datos.OperacionId, operador, lineas), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (DespachoInvalidoException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }
}