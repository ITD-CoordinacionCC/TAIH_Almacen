using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/capacidad/deficit")]
public sealed class DeficitController(ISender mediador) : ControllerBase
{
    [HttpPut("{operacion:guid}")]
    [Authorize(Policy="EvaluarDeficit")]
    public async Task<IActionResult> Evaluar(Guid operacion,[FromQuery,Required] Guid? tipo,[FromQuery,Required] DateOnly? desde,
        [FromQuery,Required] DateOnly? hasta,DatosTurno turno,CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        if (operacion==Guid.Empty) return BadRequest("Indica un UUID para la evaluación.");
        try
        {
            var comando=new EvaluarDeficit(operacion,tipo!.Value,desde!.Value,hasta!.Value,
                turno with { ClaveTurno=turno.ClaveTurno.Trim(),FuentePronostico=turno.FuentePronostico?.Trim() },actor);
            return Ok(new { id=await mediador.Send(comando,cancellationToken) });
        }
        catch (PostgresException ex) when (ex.SqlState=="P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState=="22023") { return BadRequest(ex.MessageText); }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(ex.MessageText); }
    }

    [HttpGet("{evaluacion:guid}")]
    [Authorize(Policy="ConsultarCapacidad")]
    public async Task<IActionResult> Consultar(Guid evaluacion,CancellationToken cancellationToken)
    {
        var datos=await mediador.Send(new ConsultarDeficit(evaluacion),cancellationToken);
        return datos is null ? NotFound() : Ok(datos);
    }
}
