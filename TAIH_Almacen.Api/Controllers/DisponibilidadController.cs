using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/servicios/{servicio:guid}/disponibilidad")]
[Authorize(Policy = "ConsultarDisponibilidad")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DisponibilidadController(ISender mediador) : ControllerBase
{
    [HttpGet("{tipo:guid}")]
    public async Task<ActionResult<DisponibilidadServicio>> Consultar(Guid servicio, Guid tipo,
        [FromQuery, Required] DateOnly? desde, [FromQuery, Required] DateOnly? hasta, CancellationToken cancellationToken)
    {
        if (!User.FindAll("area_id").Any(c => Guid.TryParse(c.Value, out var id) && id == servicio))
            return Forbid();
        try
        {
            var resultado = await mediador.Send(new ConsultarDisponibilidad(servicio, tipo, desde!.Value, hasta!.Value), cancellationToken);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == "22023") { return BadRequest(ex.MessageText); }
    }
}
