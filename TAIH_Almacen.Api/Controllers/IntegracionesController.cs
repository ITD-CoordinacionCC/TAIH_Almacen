using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Integraciones;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/integraciones")]
public sealed class IntegracionesController(ISender mediador) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy="SupervisarIntegraciones")]
    public async Task<IActionResult> Consultar([FromQuery] Guid? id,[FromQuery] string? folio,
        [FromQuery,RegularExpression("^(PENDIENTE|ERROR|ESCALADO|ENTREGADO|SUSTITUIDO)$")] string? estado,
        [FromQuery,Range(0,int.MaxValue)] int desplazamiento,CancellationToken cancellationToken)
        => Ok(await mediador.Send(new ConsultarIntegraciones(id,folio?.Trim(),estado,desplazamiento),cancellationToken));

    [HttpPost("{id:guid}/reintentos")]
    [Authorize(Policy="ReprocesarIntegraciones")]
    public async Task<IActionResult> Reprocesar(Guid id,CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor)
            || actor==Guid.Empty) return Forbid();
        var resultado=await mediador.Send(new ReprocesarEvento(id,actor),cancellationToken);
        return resultado is null ? NotFound() : Ok(resultado);
    }
}
