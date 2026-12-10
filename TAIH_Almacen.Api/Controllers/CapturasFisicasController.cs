using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/inventarios-fisicos/{inventarioId:guid}/capturas")]
public sealed class CapturasFisicasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy="CapturarInventario")]
    public async Task<IActionResult> Registrar(Guid inventarioId,DatosCapturaFisica datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var usuario) || usuario==Guid.Empty)
            return Forbid();
        if(inventarioId==Guid.Empty || datos.Id==Guid.Empty || datos.UbicacionId==Guid.Empty ||
            datos.ArticuloId==Guid.Empty || datos.LoteId==Guid.Empty || datos.EquipoId==Guid.Empty || datos.ResuelveId==Guid.Empty ||
            datos.Tipo is not ("MATERIAL" or "EQUIPO" or "ZONA_VACIA") ||
            datos.Cantidad is <0 or >9999999999.99m || decimal.Round(datos.Cantidad ?? 0,2)!=(datos.Cantidad ?? 0) ||
            datos.Observacion?.Length>2000 || datos.Referencia?.Length>300 ||
            datos.Incidencia is not (null or "LECTURA_ILEGIBLE" or "SIN_REFERENCIA" or "INCOMPLETO"))
            return BadRequest("Revise la identificacion y las cantidades de captura.");
        try
        {
            return Ok(new { id=await mediador.Send(new CapturarInventarioFisico(inventarioId,datos,usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet]
    [Authorize(Policy="ConsultarInventario")]
    public async Task<IActionResult> Consultar(Guid inventarioId,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarCapturasFisicas(inventarioId),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
}
