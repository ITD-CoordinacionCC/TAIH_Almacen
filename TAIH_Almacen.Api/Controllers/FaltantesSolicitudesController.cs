using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ReservarInventario")]
[Route("api/solicitudes-insumos")]
public sealed class FaltantesSolicitudesController(ISender mediador) : ControllerBase
{
    [HttpGet("{solicitudId:guid}/faltantes")]
    public async Task<IActionResult> Consultar(Guid solicitudId, CancellationToken ct)
    {
        var resultado = await mediador.Send(new ConsultarFaltantesSolicitud(solicitudId), ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
}