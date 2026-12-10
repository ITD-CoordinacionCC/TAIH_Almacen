using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosReubicacion(Guid OperacionId, Guid ExistenciaOrigenId, Guid UbicacionDestinoId, decimal Cantidad);

[ApiController]
[Route("api/reubicaciones")]
[Authorize(Policy = "ReubicarExistencias")]
public sealed class ReubicacionesController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(DatosReubicacion datos, CancellationToken cancelacion)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario) || usuario == Guid.Empty)
            return Forbid();
        if (datos.OperacionId == Guid.Empty || datos.ExistenciaOrigenId == Guid.Empty || datos.UbicacionDestinoId == Guid.Empty ||
            datos.Cantidad <= 0 || datos.Cantidad > 9999999999.99m || decimal.Round(datos.Cantidad, 2) != datos.Cantidad)
            return BadRequest("Datos de reubicacion invalidos.");
        try
        {
            var id = await mediador.Send(new ReubicarExistencia(datos.OperacionId, datos.ExistenciaOrigenId,
                datos.UbicacionDestinoId, datos.Cantidad, usuario), cancelacion);
            return Ok(new { operacionId = id });
        }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }
}
