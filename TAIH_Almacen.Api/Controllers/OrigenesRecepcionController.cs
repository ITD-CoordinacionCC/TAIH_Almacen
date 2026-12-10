using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosRecepcionOrigen(Guid Id,[Required,RegularExpression("DONACION|CANJE")] string Tipo,
    [Required,StringLength(300)] string Emisor,[Required,StringLength(60)] string ReferenciaExterna,
    [Required,StringLength(20)] string Folio,Guid? ProveedorId,Guid? TramiteCanjeId,IReadOnlyList<DatosPartidaRecepcion> Partidas);
public sealed record RevisionOrigen(bool Aprobar,[Required,StringLength(60)] string Documento,DateOnly Fecha,
    [Required,StringLength(300)] string Emisor,[Required,StringLength(2000)] string Evidencia,
    [Required,StringLength(2000)] string Restricciones,bool RestriccionesVerificadas);

[ApiController]
[Route("api/recepciones")]
[Authorize(Policy="GestionarRecepcion")]
public sealed class OrigenesRecepcionController(ISender mediador) : ControllerBase
{
    [HttpPost("origenes")]
    public async Task<IActionResult> Registrar(DatosRecepcionOrigen datos,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(datos.Id==Guid.Empty || datos.ProveedorId==Guid.Empty || datos.TramiteCanjeId==Guid.Empty ||
           datos.Partidas is null || datos.Partidas.Count==0 || datos.Partidas.Any(p=>p is null || p.ArticuloId==Guid.Empty ||
               p.UbicacionDestinoId is null || p.UbicacionDestinoId==Guid.Empty || p.Recibida<0 || p.Recibida>9999999999.99m ||
               decimal.Round(p.Recibida,2)!=p.Recibida || p.Lote?.Length>40 || p.Observaciones?.Length>300 ||
               p.Condicion is not ("CORRECTA" or "DANADA" or "CADUCIDAD_CORTA" or "NO_CONFORME" or "DOCUMENTACION_INCOMPLETA")))
            return BadRequest("Revise origen, ubicacion CENTRAL y partidas.");
        try
        {
            var id=await mediador.Send(new CapturarRecepcionOrigen(datos.Id,JsonSerializer.SerializeToElement(datos,JsonSerializerOptions.Web),usuario),ct);
            return Ok(new { recepcionId=id });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpPost("{id:guid}/origen/revision")]
    [Authorize(Policy="RevisarOrigenRecepcion")]
    public async Task<IActionResult> Revisar(Guid id,RevisionOrigen datos,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(id==Guid.Empty || datos.Fecha==default) return BadRequest("Indique recepcion y fecha del documento.");
        try
        {
            return Ok(new { recepcionId=await mediador.Send(new RevisarRecepcionOrigen(id,JsonSerializer.SerializeToElement(datos,JsonSerializerOptions.Web),usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet("{id:guid}/origen")]
    public async Task<IActionResult> Consultar(Guid id,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarRecepcionOrigen(id),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
    private bool TryUsuario(out Guid usuario)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out usuario) && usuario!=Guid.Empty;
}
