using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosReporteMerma(Guid OperacionId, Guid ExistenciaId, Guid? ConteoDetalleId,
    decimal Cantidad, string Causa, string Observacion);

[ApiController]
[Authorize(Policy = "ReportarMerma")]
[Route("api/mermas")]
public sealed class MermasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Reportar(DatosReporteMerma datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        var causa = datos.Causa?.Trim().ToUpperInvariant();
        if (datos.OperacionId == Guid.Empty || datos.ExistenciaId == Guid.Empty || datos.ConteoDetalleId == Guid.Empty ||
            datos.Cantidad <= 0 || datos.Cantidad > 9999999999.99m ||
            decimal.Round(datos.Cantidad, 2) != datos.Cantidad ||
            causa is not ("CADUCIDAD" or "DANO" or "EXTRAVIO" or "CONTAMINACION" or "OBSOLESCENCIA" or "OTRO") ||
            string.IsNullOrWhiteSpace(datos.Observacion) || datos.Observacion.Length > 300)
            return BadRequest(new { mensaje = "Indica existencia, cantidad, causa y observacion validas." });

        try
        {
            var resultado = await mediador.Send(new ReportarMerma(datos.OperacionId, datos.ExistenciaId,
                datos.ConteoDetalleId, operador, datos.Cantidad, causa, datos.Observacion.Trim()), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (MermaInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }
}