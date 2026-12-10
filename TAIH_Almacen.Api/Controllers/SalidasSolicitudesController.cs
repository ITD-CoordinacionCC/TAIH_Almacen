using System.Security.Claims;
using MediatR;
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