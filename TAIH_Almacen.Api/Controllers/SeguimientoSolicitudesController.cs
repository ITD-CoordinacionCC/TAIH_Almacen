using System.Security.Claims;
using System.Text;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy = "ConsultarSeguimientoSolicitud")]
[Route("api/solicitudes-insumos")]
public sealed class SeguimientoSolicitudesController(ISender mediador) : ControllerBase
{
    [HttpGet("{folio}/seguimiento")]
    public async Task<IActionResult> Consultar(string folio, CancellationToken ct)
    {
        if (!TryObtenerAmbito(out var area))
            return Forbid();

        var seguimiento = await mediador.Send(new ConsultarSeguimientoSolicitud(folio, area), ct);
        return seguimiento.HasValue ? Ok(seguimiento.Value) : NotFound();
    }

    [HttpGet("{folio}/comprobantes/{folioSalida}")]
    public async Task<IActionResult> Descargar(string folio, string folioSalida, CancellationToken ct)
    {
        if (!TryObtenerAmbito(out var area))
            return Forbid();

        var comprobante = await mediador.Send(new DescargarComprobanteSolicitud(folio, folioSalida, area), ct);
        if (!comprobante.HasValue)
            return NotFound();

        return File(Encoding.UTF8.GetBytes(comprobante.Value.GetRawText()), "application/json", "comprobante.json");
    }

    private bool TryObtenerAmbito(out Guid? area)
    {
        area = null;
        if (User.HasClaim("permiso", "almacen.solicitudes.seguimiento.global"))
            return true;

        if (!Guid.TryParse(User.FindFirstValue("area_id"), out var identificador) || identificador == Guid.Empty)
            return false;
        area = identificador;
        return true;
    }
}