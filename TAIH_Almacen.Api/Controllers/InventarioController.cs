using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ConsultarInventario")]
[Route("api/inventario")]
public sealed class InventarioController(ISender mediador) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Existencia>>> Consultar(
        [FromQuery, Required] string unidad, [FromQuery, Required] string almacen,
        [FromQuery] string? clave, [FromQuery] string? lote, [FromQuery] string? ubicacion,
        [FromQuery] EstadoExistencia? estado, CancellationToken cancelacion)
    {
        var consulta = new ConsultarInventario(unidad, almacen, clave, lote, ubicacion, estado);
        try { return Ok(await mediador.Send(consulta, cancelacion)); }
        catch (UnidadInventarioDistintaException) { return BadRequest("La unidad no corresponde a esta base de inventario."); }
    }
}
