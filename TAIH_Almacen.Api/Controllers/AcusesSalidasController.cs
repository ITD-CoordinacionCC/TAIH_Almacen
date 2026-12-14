using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosAcuseSalida(IReadOnlyList<PartidaAcuse> Partidas);

[ApiController]
[Authorize(Policy = "ConfirmarAcuseSalida")]
[Route("api/salidas")]
public sealed class AcusesSalidasController(ISender mediador) : ControllerBase
{
    [HttpPost("{folioSalida}/acuse")]
    public async Task<IActionResult> Confirmar(string folioSalida, DatosAcuseSalida datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (User.HasClaim("rol", "SERVICIO"))
            usuario = User.FindFirstValue("almacen_solicitante");
        if (!Guid.TryParse(usuario, out var receptor) || receptor == Guid.Empty)
            return Unauthorized();
        if (!Guid.TryParse(User.FindFirstValue("area_id"), out var area) || area == Guid.Empty)
            return Forbid();

        if (datos.Partidas is not { Count: > 0 } partidas || partidas.Any(p =>
            p is null || p.PartidaSalidaId == Guid.Empty || !CantidadValida(p.Aceptada) ||
            !CantidadValida(p.Rechazada) || p.Aceptada + p.Rechazada <= 0 ||
            (p.Rechazada > 0 && string.IsNullOrWhiteSpace(p.Motivo)) || p.Motivo?.Length > 500) ||
            partidas.Select(p => p.PartidaSalidaId).Distinct().Count() != partidas.Count)
            return BadRequest(new { mensaje = "Indica partidas distintas, cantidades validas y motivo de rechazo." });

        try
        {
            var resultado = await mediador.Send(new ConfirmarAcuseSalida(folioSalida, area, receptor, partidas), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (AcuseInvalidoException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    private static bool CantidadValida(decimal cantidad)
        => cantidad >= 0 && cantidad <= 9999999999.99m && decimal.Round(cantidad, 2) == cantidad;
}