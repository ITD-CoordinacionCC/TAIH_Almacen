using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ConsultarKardex")]
[Route("api/kardex")]
public sealed class KardexController(ISender mediador) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Consultar([FromQuery] Guid articulo, [FromQuery] Guid ubicacion,
        [FromQuery] Guid? lote, [FromQuery] DateTimeOffset desde, [FromQuery] DateTimeOffset hasta,
        CancellationToken cancellationToken)
    {
        if (articulo == Guid.Empty || ubicacion == Guid.Empty || desde == default || desde >= hasta)
            return BadRequest("Indica artículo, ubicación y un período válido.");
        return Ok(await mediador.Send(new ConsultarKardex(articulo, ubicacion, lote, desde, hasta), cancellationToken));
    }

    [HttpGet("movimientos/{id:long}/comprobante")]
    public async Task<IActionResult> Comprobante(long id, CancellationToken cancellationToken)
    {
        var resultado = await mediador.Send(new ConsultarComprobante(id), cancellationToken);
        return resultado.HasValue ? Ok(resultado.Value) : NotFound();
    }
}
