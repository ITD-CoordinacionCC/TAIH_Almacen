using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosSolicitudInsumos(
    Guid BorradorId,
    Guid AreaSolicitanteId,
    string ModuloOrigen,
    string Prioridad,
    IReadOnlyList<PartidaSolicitud> Partidas, DateTimeOffset? RequeridaPara = null);

[ApiController]
[Authorize(Policy = "GestionarSolicitudes")]
[Route("api/solicitudes-insumos")]
public sealed class SolicitudesInsumosController(ISender mediador, ILogger<SolicitudesInsumosController> logger)
    : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Recibir([FromBody] DatosSolicitudInsumos datos, CancellationToken cancelacion)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (User.HasClaim("rol", "SERVICIO"))
        {
            if (!User.HasClaim("almacen_modulo_origen", datos.ModuloOrigen) ||
                !Guid.TryParse(User.FindFirstValue("area_id"), out var area) || area != datos.AreaSolicitanteId)
                return Forbid();

            usuario = User.FindFirstValue("almacen_solicitante");
        }

        if (!Guid.TryParse(usuario, out var solicitadoPor))
            return Unauthorized(new { observacion = "El token debe identificar al solicitante con un UUID." });
        if (datos.Partidas is null || datos.Partidas.Any(p => p is null))
            return BadRequest(new { observacion = "La solicitud debe incluir partidas válidas." });

        var resultado = await mediador.Send(new RecibirSolicitudInsumos(
            datos.BorradorId, datos.AreaSolicitanteId, datos.ModuloOrigen,
            solicitadoPor, datos.Prioridad, datos.Partidas, datos.RequeridaPara), cancelacion);

        if (resultado.Observacion is not null)
            logger.LogWarning("CU-14 borrador {BorradorId}: {Observacion}", datos.BorradorId, resultado.Observacion);

        object respuesta = datos.ModuloOrigen == "URG"
            ? new { data = new { type = "requisicion", attributes = new { folio = resultado.Folio } } }
            : new { resultado.Id, resultado.Folio };
        return resultado.Estado switch
        {
            EstadoSolicitudInsumos.Creada => StatusCode(201, respuesta),
            EstadoSolicitudInsumos.Existente => Ok(respuesta),
            EstadoSolicitudInsumos.Invalida => BadRequest(new { resultado.Observacion }),
            EstadoSolicitudInsumos.AreaNoHabilitada or EstadoSolicitudInsumos.ArticulosNoDisponibles
                => UnprocessableEntity(new { resultado.Observacion }),
            EstadoSolicitudInsumos.Conflicto => Conflict(new { resultado.Observacion }),
            _ => throw new InvalidOperationException("Estado de solicitud no reconocido.")
        };
    }
}
