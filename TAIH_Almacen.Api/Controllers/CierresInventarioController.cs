using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/inventarios-fisicos/{inventarioId:guid}/cierre")]
public sealed class CierresInventarioController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy="AutorizarCierreInventario")]
    public async Task<IActionResult> Cerrar(Guid inventarioId,AutorizacionCierreFisico datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var usuario) || usuario==Guid.Empty)
            return Forbid();
        if(inventarioId==Guid.Empty || datos.OperacionId==Guid.Empty || string.IsNullOrWhiteSpace(datos.Evidencia) ||
            datos.Evidencia.Length>2000 || string.IsNullOrWhiteSpace(datos.Destinatario) || datos.Destinatario.Length>300 ||
            datos.Partidas is null || datos.Partidas.Count==0 || datos.Partidas.Any(p=>p is null || p.CapturaId==Guid.Empty ||
                p.DetalleId==Guid.Empty || p.EquipoId==Guid.Empty || p.InvestigacionId==Guid.Empty ||
                p.SaldoEsperado<0 || p.SaldoEsperado>9999999999.99m || p.CantidadAprobada<0 || p.CantidadAprobada>9999999999.99m ||
                decimal.Round(p.SaldoEsperado,2)!=p.SaldoEsperado || decimal.Round(p.CantidadAprobada,2)!=p.CantidadAprobada ||
                string.IsNullOrWhiteSpace(p.Justificacion) || p.Justificacion.Length>2000 ||
                string.IsNullOrWhiteSpace(p.Evidencia) || p.Evidencia.Length>2000))
            return BadRequest("Indique operacion, evidencia, destinatario y aprobacion completa de cada partida.");
        try
        {
            return Ok(new { operacionId=await mediador.Send(new CerrarInventarioFisico(inventarioId,datos,usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet]
    [Authorize(Policy="ConsultarInventario")]
    public async Task<IActionResult> Consultar(Guid inventarioId,CancellationToken ct)
    {
        var acta=await mediador.Send(new ConsultarActaInventario(inventarioId),ct);
        return acta is null ? NotFound() : Ok(acta);
    }
}
