using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosTramiteCaducidad(Guid Id, [Required,RegularExpression("CANJE|REDISTRIBUCION")] string Tipo,
    Guid ExistenciaId, decimal Cantidad, [Required,StringLength(300)] string Destino, Guid? ProveedorId,
    [Required,StringLength(20)] string FolioSalida);
public sealed record DecisionTramite(bool Aprobar,[Required,StringLength(300)] string Emisor,DateOnly Fecha,
    [Required,StringLength(200)] string Referencia,[Required,StringLength(2000)] string Evidencia);
public sealed record ReposicionTramite(Guid RecepcionId,Guid OperacionId);
public sealed record AcuseTramite(bool Aceptada,[Required,StringLength(200)] string Folio,[Required,StringLength(2000)] string Evidencia);

[ApiController]
[Route("api/tramites-caducidad")]
[Authorize(Policy="GestionarTramitesCaducidad")]
public sealed class TramitesCaducidadController(ISender mediador) : ControllerBase
{
    [HttpGet("candidatos")]
    public async Task<IActionResult> Candidatos(CancellationToken ct)
        => Ok(await mediador.Send(new ConsultarCandidatosCaducidad(),ct));

    [HttpPost]
    public Task<IActionResult> Crear(DatosTramiteCaducidad datos,CancellationToken ct)
    {
        if(datos.ExistenciaId==Guid.Empty || datos.Cantidad<=0 || datos.Cantidad>9999999999.99m ||
            decimal.Round(datos.Cantidad,2)!=datos.Cantidad || (datos.Tipo=="CANJE" && (datos.ProveedorId is null || datos.ProveedorId==Guid.Empty)))
            return Task.FromResult<IActionResult>(BadRequest("Revise existencia, cantidad y proveedor."));
        return Ejecutar(datos.Id,AccionTramite.Crear,datos,ct);
    }
    [HttpPost("{id:guid}/decision")]
    [Authorize(Policy="AutorizarTramitesCaducidad")]
    public Task<IActionResult> Resolver(Guid id,DecisionTramite datos,CancellationToken ct)
        => datos.Fecha==default ? Task.FromResult<IActionResult>(BadRequest("Indique la fecha del documento.")) : Ejecutar(id,AccionTramite.Resolver,datos,ct);
    [HttpPost("{id:guid}/salida")]
    public Task<IActionResult> Despachar(Guid id,CancellationToken ct) => Ejecutar(id,AccionTramite.Despachar,new {},ct);
    [HttpPost("{id:guid}/reposiciones")]
    public Task<IActionResult> Reponer(Guid id,ReposicionTramite datos,CancellationToken ct)
        => datos.RecepcionId==Guid.Empty || datos.OperacionId==Guid.Empty
            ? Task.FromResult<IActionResult>(BadRequest("Indique recepcion y operacion.")) : Ejecutar(id,AccionTramite.Reponer,datos,ct);
    [HttpPost("{id:guid}/acuse")]
    public Task<IActionResult> Acusar(Guid id,AcuseTramite datos,CancellationToken ct) => Ejecutar(id,AccionTramite.Acusar,datos,ct);
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Consultar(Guid id,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarTramiteCaducidad(id),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
    private async Task<IActionResult> Ejecutar(Guid id,AccionTramite accion,object datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        if(id==Guid.Empty) return BadRequest("Indique un identificador de tramite.");
        try
        {
            var resultado=await mediador.Send(new GestionarTramiteCaducidad(id,accion,actor,JsonSerializer.SerializeToElement(datos,JsonSerializerOptions.Web)),ct);
            return Ok(new { id=resultado });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505" or "23503") { return Conflict(new { mensaje=ex.MessageText }); }
    }
}
