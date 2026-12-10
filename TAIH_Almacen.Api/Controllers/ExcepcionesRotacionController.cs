using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosExcepcionRotacion(Guid OperacionId,Guid DetalleId,Guid ExistenciaId,
    int DiasMinimosDestino,decimal Cantidad,string Motivo);

[ApiController]
[Route("api/rotacion/excepciones")]
[Authorize(Policy="AprobarRotacion")]
public sealed class ExcepcionesRotacionController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Aprobar(DatosExcepcionRotacion datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        if(datos.OperacionId==Guid.Empty || datos.DetalleId==Guid.Empty || datos.ExistenciaId==Guid.Empty ||
           datos.DiasMinimosDestino is <0 or >3650 || datos.Cantidad<=0 || datos.Cantidad>9999999999.99m ||
           decimal.Round(datos.Cantidad,2)!=datos.Cantidad || string.IsNullOrWhiteSpace(datos.Motivo) || datos.Motivo.Length>2000)
            return BadRequest("Indique operacion, partida, saldo, cantidad, vida util y motivo.");
        try
        {
            var id=await mediador.Send(new AprobarExcepcionRotacion(datos.OperacionId,datos.DetalleId,datos.ExistenciaId,
                datos.DiasMinimosDestino,datos.Cantidad,datos.Motivo,actor),ct);
            return Ok(new { operacionId=id });
        }
        catch(InvalidOperationException ex) { return Conflict(new { mensaje=ex.Message }); }
    }
}
