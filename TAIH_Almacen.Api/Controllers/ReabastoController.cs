using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/reabasto")]
public sealed class ReabastoController(ISender mediador, IConfiguration configuracion) : ControllerBase
{
    [Authorize(Policy = "ConsultarReabasto")]
    [HttpGet("desabasto")]
    public async Task<IActionResult> Consultar([FromQuery, Required] string unidad,
        [FromQuery, Required] bool? considerarEntradas, [FromQuery] string? clave, CancellationToken cancellationToken)
    {
        if (!UnidadValida(unidad)) return BadRequest("La unidad no corresponde a la base configurada.");
        return Ok(await mediador.Send(new ConsultarDesabasto(clave, considerarEntradas!.Value), cancellationToken));
    }

    [Authorize(Policy = "ProponerReabasto")]
    [HttpPost("propuestas/{clave}")]
    public async Task<IActionResult> Proponer(string clave, [FromQuery, Required] string unidad,
        [FromQuery, Required] bool? considerarEntradas, CancellationToken cancellationToken)
    {
        if (!UnidadValida(unidad)) return BadRequest("La unidad no corresponde a la base configurada.");
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario)
            || usuario == Guid.Empty) return Forbid();
        var resultado = await mediador.Send(new ProponerReposicion(clave, considerarEntradas!.Value, usuario), cancellationToken);
        return resultado is null ? NotFound() : Ok(resultado);
    }

    private bool UnidadValida(string unidad) => string.Equals(unidad, configuracion["Inventario:UnidadMedica"], StringComparison.Ordinal);
}
