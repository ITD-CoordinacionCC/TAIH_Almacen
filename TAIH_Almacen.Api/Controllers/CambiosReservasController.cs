using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosCambioReserva(string Accion, DateTimeOffset? NuevaFecha, string Motivo);

[ApiController]
[Authorize(Policy = "ReservarInventario")]
[Route("api/solicitudes-insumos")]
public sealed class CambiosReservasController(ISender mediador) : ControllerBase
{
    [HttpPatch("{folio}/reservas")]
    public async Task<IActionResult> Cambiar(string folio, DatosCambioReserva datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        var accion = datos.Accion?.Trim().ToUpperInvariant();
        if (accion is not ("CANCELAR" or "REPROGRAMAR") ||
            string.IsNullOrWhiteSpace(datos.Motivo) || datos.Motivo.Length > 500 ||
            (accion == "CANCELAR" && datos.NuevaFecha.HasValue) ||
            (accion == "REPROGRAMAR" && (datos.NuevaFecha is null || datos.NuevaFecha <= DateTimeOffset.UtcNow)))
            return BadRequest(new { mensaje = "Indica accion, motivo y una fecha futura al reprogramar." });

        var resultado = await mediador.Send(new CambiarReservaSolicitud(
            folio, operador, accion == "CANCELAR", datos.NuevaFecha, datos.Motivo.Trim()), ct);
        if (resultado is null)
            return NotFound();

        return resultado.Aplicado ? Ok(resultado) : Conflict(resultado);
    }
}