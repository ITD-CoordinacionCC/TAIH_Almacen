using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ReservarInventario")]
[Route("api/solicitudes-insumos")]
public sealed class ReservasSolicitudesController(ISender mediador) : ControllerBase
{
    [HttpPost("{solicitudId:guid}/reservas")]
    public async Task<IActionResult> Reservar(Guid solicitudId, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        var resultado = await mediador.Send(new ReservarSolicitud(solicitudId, operador), ct);
        if (resultado.Folio is null)
            return NotFound();
        if (!resultado.PuedeReservar)
            return Conflict(new { mensaje = "La solicitud debe estar autorizada o en surtido." });

        return Ok(resultado);
    }
}