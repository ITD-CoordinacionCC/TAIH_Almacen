using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosEvaluacionSolicitud(
    string Decision,
    string? MotivoGeneral,
    IReadOnlyList<PartidaEvaluada>? Partidas);

[ApiController]
[Authorize(Policy = "AutorizarSolicitudes")]
[Route("api/solicitudes-insumos")]
public sealed class EvaluacionesSolicitudesController(ISender mediador) : ControllerBase
{
    [HttpPatch("{solicitudId:guid}/evaluacion")]
    public async Task<IActionResult> Evaluar(
        Guid solicitudId, [FromBody] DatosEvaluacionSolicitud datos, CancellationToken cancelacion)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var resueltoPor))
            return Unauthorized(new { observacion = "El token debe identificar al autorizador con un UUID." });
        var decision = datos.Decision?.ToUpperInvariant() switch
        {
            "APROBAR" => DecisionSolicitudInsumos.Aprobar,
            "RECHAZAR" => DecisionSolicitudInsumos.Rechazar,
            "DEVOLVER" => DecisionSolicitudInsumos.Devolver,
            _ => (DecisionSolicitudInsumos?)null
        };
        if (decision is null || datos.Partidas?.Any(p => p is null) == true)
            return BadRequest(new { observacion = "La decisión o las partidas no son válidas." });

        var resultado = await mediador.Send(new EvaluarSolicitudInsumos(
            solicitudId, resueltoPor, decision.Value, datos.MotivoGeneral, datos.Partidas), cancelacion);
        return resultado.Estado switch
        {
            EstadoEvaluacionSolicitud.Aplicada => Ok(new
            {
                resultado.SolicitudId,
                resultado.Folio,
                decision = decision.Value.ToString().ToUpperInvariant(),
                requiereNuevoBorrador = decision == DecisionSolicitudInsumos.Devolver
            }),
            EstadoEvaluacionSolicitud.Invalida => BadRequest(new { resultado.Observacion }),
            EstadoEvaluacionSolicitud.NoEncontrada => NotFound(new { resultado.Observacion }),
            EstadoEvaluacionSolicitud.EstadoNoPermiteEvaluar or EstadoEvaluacionSolicitud.ConflictoDeFunciones
                => Conflict(new { resultado.Observacion }),
            _ => throw new InvalidOperationException("Estado de evaluación no reconocido.")
        };
    }
}
