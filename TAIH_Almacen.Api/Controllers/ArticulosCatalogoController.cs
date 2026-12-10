using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ConsultarArticuloCatalogo")]
[Route("api/articulos")]
public sealed class ArticulosCatalogoController(ISender mediador) : ControllerBase
{
    [HttpGet("{claveArticulo}")]
    public async Task<IActionResult> Consultar(string claveArticulo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(claveArticulo) || claveArticulo.Length > 30)
            return BadRequest();

        var articulo = await mediador.Send(new ConsultarArticuloCatalogo(claveArticulo), ct);
        return articulo is null ? NotFound() : Ok(new { data = new { type = "articulo", attributes = articulo } });
    }
}