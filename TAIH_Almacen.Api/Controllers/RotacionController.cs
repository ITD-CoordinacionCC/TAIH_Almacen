using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/rotacion")]
[Authorize(Policy="ConsultarInventario")]
public sealed class RotacionController(ISender mediador) : ControllerBase
{
    [HttpGet("{detalle:guid}")]
    public async Task<IActionResult> Consultar(Guid detalle,[FromQuery] int? diasMinimosDestino,CancellationToken ct)
    {
        if(detalle==Guid.Empty || diasMinimosDestino is null or <0 or >3650)
            return BadRequest("Indique la partida autorizada y la vida util minima del destino.");
        return Ok(await mediador.Send(new SeleccionarRotacion(detalle,diasMinimosDestino.Value),ct));
    }
}
