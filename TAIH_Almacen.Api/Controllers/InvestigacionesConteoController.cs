using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record OrdenReconteo(Guid Id,Guid CapturaId,Guid ContadorId,[Required,StringLength(2000)] string Motivo);
public sealed record DatosReconteo(decimal Cantidad,[Required,StringLength(2000)] string Evidencia,[StringLength(2000)] string? Observacion);
public sealed record ResolucionInvestigacion([Required,StringLength(2000)] string Causa,[Required,StringLength(2000)] string Propuesta,
    [Required,StringLength(2000)] string Evidencia,[StringLength(300)] string? Autoridad);

[ApiController]
[Route("api/investigaciones-conteo")]
public sealed class InvestigacionesConteoController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy="InvestigarConteo")]
    public Task<IActionResult> Ordenar(OrdenReconteo datos,CancellationToken ct)
    {
        if(datos.CapturaId==Guid.Empty || datos.ContadorId==Guid.Empty)
            return Task.FromResult<IActionResult>(BadRequest("Indique captura y segundo contador."));
        return Ejecutar(datos.Id,AccionInvestigacion.Ordenar,datos,ct);
    }
    [HttpPost("{id:guid}/reconteo")]
    [Authorize(Policy="CapturarInventario")]
    public Task<IActionResult> Recontar(Guid id,DatosReconteo datos,CancellationToken ct)
    {
        if(datos.Cantidad<0 || datos.Cantidad>9999999999.99m || decimal.Round(datos.Cantidad,2)!=datos.Cantidad)
            return Task.FromResult<IActionResult>(BadRequest("Cantidad de reconteo invalida."));
        return Ejecutar(id,AccionInvestigacion.Recontar,datos,ct);
    }
    [HttpPost("{id:guid}/resolucion")]
    [Authorize(Policy="InvestigarConteo")]
    public Task<IActionResult> Resolver(Guid id,ResolucionInvestigacion datos,CancellationToken ct)
        => Ejecutar(id,AccionInvestigacion.Resolver,datos,ct);
    [HttpGet("{id:guid}")]
    [Authorize(Policy="ConsultarInventario")]
    public async Task<IActionResult> Consultar(Guid id,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarInvestigacion(id),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
    private async Task<IActionResult> Ejecutar(Guid id,AccionInvestigacion accion,object datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var usuario) || usuario==Guid.Empty)
            return Forbid();
        if(id==Guid.Empty) return BadRequest("Indique investigacion.");
        try
        {
            return Ok(new { id=await mediador.Send(new GestionarInvestigacion(id,accion,
                JsonSerializer.SerializeToElement(datos,JsonSerializerOptions.Web),usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
}
