using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/capacidad")]
[Authorize(Policy="ConsultarCapacidad")]
public sealed class CapacidadController(ISender mediador) : ControllerBase
{
    [HttpGet("{tipo:guid}")]
    public async Task<IActionResult> Estimar(Guid tipo,[FromQuery,Required] DateOnly? desde,
        [FromQuery,Required] DateOnly? hasta,CancellationToken cancellationToken)
    {
        try { return Ok(await mediador.Send(new EstimarCapacidad(tipo,desde!.Value,hasta!.Value),cancellationToken)); }
        catch (PostgresException ex) when (ex.SqlState=="P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState=="22023") { return BadRequest(ex.MessageText); }
    }
}
