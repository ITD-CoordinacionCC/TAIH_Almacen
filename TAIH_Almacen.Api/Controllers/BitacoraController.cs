using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/bitacora")]
[Authorize(Policy = "ConsultarBitacora")]
public sealed class BitacoraController(ISender mediador) : ControllerBase
{
    public sealed record Adjunto([Required, StringLength(500)] string Referencia);

    [HttpGet]
    public async Task<IActionResult> Consultar([FromQuery] string? folio, [FromQuery] Guid? actor,
        [FromQuery] DateTimeOffset? desde, [FromQuery] DateTimeOffset? hasta, CancellationToken cancellationToken,
        [FromQuery, Range(1,200)] int limite = 100, [FromQuery, Range(0,int.MaxValue)] int desplazamiento = 0)
    {
        if (desde >= hasta) return BadRequest("La fecha final debe ser posterior a la inicial.");
        return Ok(await mediador.Send(new ConsultarBitacora(folio?.Trim(), actor, desde, hasta, limite, desplazamiento), cancellationToken));
    }

    [HttpPut("{evento:long}/adjuntos-faltantes/{operacion:guid}")]
    [Authorize(Policy = "ReportarIncidenciaAuditoria")]
    public async Task<IActionResult> Reportar(long evento, Guid operacion, Adjunto datos, CancellationToken cancellationToken)
    {
        if (evento <= 0 || operacion == Guid.Empty) return BadRequest("Indica el evento y el identificador de la operación.");
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var actor)
            || actor == Guid.Empty) return Forbid();
        try
        {
            var id = await mediador.Send(new ReportarAdjuntoFaltante(evento, operacion, datos.Referencia.Trim(), actor), cancellationToken);
            return Ok(new { id });
        }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(ex.MessageText); }
    }
}
