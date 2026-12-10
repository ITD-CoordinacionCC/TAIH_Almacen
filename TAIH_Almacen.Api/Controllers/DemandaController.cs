using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/demanda")]
public sealed class DemandaController(ISender mediador) : ControllerBase
{
    public sealed record Importacion([Required,StringLength(120)] string Origen,
        [Required,RegularExpression("^(CONSULTA|PROCEDIMIENTO|EGRESO|EPISODIO|DIA_CAMA)$")] string Unidad,
        [Required,StringLength(200)] string Definicion,[Required,StringLength(100)] string ZonaHoraria,
        int? TotalInformado,int? Derechohabientes,int? NoDerechohabientes,int? Pendientes,VinculoConsumo[]? Vinculos);

    [HttpPut("tipos/{tipo:guid}/versiones/{version:int}")]
    [Authorize(Policy="ImportarDemanda")]
    public Task<IActionResult> Importar(Guid tipo,int version,[FromQuery,Required] DateOnly? desde,
        [FromQuery,Required] DateOnly? hasta,Importacion entrada,CancellationToken cancellationToken)
    {
        var vinculos=entrada.Vinculos ?? [];
        if (vinculos.Any(v=>v is null || v.EventoId==Guid.Empty)) return Task.FromResult<IActionResult>(BadRequest("Indica los eventos de consumo."));
        var datos=new DatosDemanda(entrada.Origen.Trim(),entrada.Unidad,entrada.Definicion.Trim(),entrada.ZonaHoraria.Trim(),
            entrada.TotalInformado,entrada.Derechohabientes,entrada.NoDerechohabientes,entrada.Pendientes,
            vinculos.OrderBy(v=>v.EventoId).ToArray());
        return Escribir(actor=>new ImportarDemanda(tipo,desde!.Value,hasta!.Value,version,datos,actor),cancellationToken);
    }

    [HttpPut("cortes/{id:guid}/publicacion")]
    [Authorize(Policy="PublicarDemanda")]
    public Task<IActionResult> Publicar(Guid id,CancellationToken cancellationToken)
        => Escribir(actor=>new PublicarDemanda(id,actor),cancellationToken);

    [HttpGet("cortes/{id:guid}")]
    [Authorize(Policy="ConsultarDemanda")]
    public async Task<IActionResult> Obtener(Guid id,CancellationToken cancellationToken)
    {
        var corte=await mediador.Send(new ConsultarCorte(id),cancellationToken);
        return corte is null ? NotFound() : Ok(corte);
    }

    [HttpGet("servicios/{servicio:guid}/cobertura")]
    [Authorize(Policy="ConsultarDemanda")]
    public async Task<IActionResult> Cobertura(Guid servicio,[FromQuery,Required] DateOnly? desde,
        [FromQuery,Required] DateOnly? hasta,CancellationToken cancellationToken)
    {
        if (hasta<desde) return BadRequest("La fecha final debe ser igual o posterior a la inicial.");
        return Ok(await mediador.Send(new ConsultarCoberturaGrupos(servicio,desde!.Value,hasta!.Value),cancellationToken));
    }

    private async Task<IActionResult> Escribir(Func<Guid,IRequest<Guid>> comando,CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        try { return Ok(new { id=await mediador.Send(comando(actor),cancellationToken) }); }
        catch (PostgresException ex) when (ex.SqlState=="P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState=="22023") { return BadRequest(ex.MessageText); }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(ex.MessageText); }
    }
}
