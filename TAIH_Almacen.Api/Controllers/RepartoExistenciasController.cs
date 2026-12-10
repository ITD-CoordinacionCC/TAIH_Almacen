using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosReparto(Guid ArticuloId, string Justificacion);

[ApiController]
[Authorize(Policy = "PriorizarReparto")]
[Route("api/solicitudes-insumos/repartos")]
public sealed class RepartoExistenciasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Repartir(DatosReparto datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        if (datos.ArticuloId == Guid.Empty || string.IsNullOrWhiteSpace(datos.Justificacion) ||
            datos.Justificacion.Length > 500)
            return BadRequest(new { mensaje = "Indica el articulo y una justificacion de hasta 500 caracteres." });

        var asignaciones = await mediador.Send(new PriorizarReparto(
            datos.ArticuloId, operador, datos.Justificacion.Trim()), ct);
        return Ok(asignaciones);
    }
}