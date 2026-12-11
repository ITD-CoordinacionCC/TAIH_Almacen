using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "BuscarCatalogoInventario")]
[Route("api/catalogo/insumos")]
public sealed class CatalogoInsumosController(ISender mediador) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Buscar([FromQuery] string q, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length is < 2 or > 100)
            return BadRequest(new { mensaje = "Escribe entre 2 y 100 caracteres de la clave o nombre." });

        return Ok(await mediador.Send(new ConsultarCatalogoInsumos(q.Trim()), ct));
    }
}
