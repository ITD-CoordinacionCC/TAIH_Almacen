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
        [FromQuery, Required] string almacen,
        [FromQuery] string? clave, [FromQuery] string? lote, [FromQuery] string? ubicacion,
        [FromQuery] EstadoExistencia? estado, CancellationToken cancelacion)
    {
        if (Request.Query.ContainsKey("unidad"))
            return BadRequest("La base v2 identifica el almacén y la ubicación. Omite el filtro unidad.");
        var consulta = new ConsultarInventario(almacen, clave, lote, ubicacion, estado);
        return Ok(await mediador.Send(consulta, cancelacion));
    }
}
