using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/fichas-consumo")]
public sealed class FichasConsumoController(ISender mediador) : ControllerBase
{
    public sealed record Borrador(Guid TipoAtencionId, [Required,RegularExpression("^(CONSULTA|PROCEDIMIENTO|EPISODIO|DIA_CAMA)$")] string Unidad,
        [Required] DateOnly? VigenteDesde, [Required,MinLength(1)] Guid[] Criticos, [Required] ConsumoPorEvento[] Consumos);
    public sealed record Aprobacion([Required,StringLength(500)] string EvidenciaClinica);

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "ConfigurarConsumo")]
    public Task<IActionResult> Guardar(Guid id, Borrador datos, CancellationToken cancellationToken)
        => Escribir(id, actor => new GuardarFicha(id,datos.TipoAtencionId,datos.Unidad,datos.VigenteDesde!.Value,
            datos.Criticos,datos.Consumos,actor),cancellationToken);

    [HttpPost]
    [Authorize(Policy = "ConfigurarConsumo")]
    public async Task<IActionResult> Crear(Borrador datos,
        [Microsoft.Extensions.DependencyInjection.FromKeyedServices("principal")] Npgsql.NpgsqlDataSource principal,
        CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT gen_random_uuid()");
        var id = (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
        return await Guardar(id, datos, cancellationToken);
    }

    [HttpPut("{id:guid}/aprobacion")]
    [Authorize(Policy = "AprobarConsumo")]
    public Task<IActionResult> Aprobar(Guid id, Aprobacion datos, CancellationToken cancellationToken)
        => Escribir(id, actor => new AprobarFicha(id,datos.EvidenciaClinica.Trim(),actor),cancellationToken);

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "LeerConsumo")]
    public Task<IActionResult> Version(Guid id, CancellationToken cancellationToken)
        => Leer(new ConsultarFicha(id,null,null),cancellationToken);

    [HttpGet("vigente/{tipo:guid}")]
    [Authorize(Policy = "LeerConsumo")]
    public Task<IActionResult> Vigente(Guid tipo, [FromQuery,Required] DateOnly? fecha, CancellationToken cancellationToken)
        => Leer(new ConsultarFicha(null,tipo,fecha),cancellationToken);

    private async Task<IActionResult> Leer(ConsultarFicha consulta, CancellationToken cancellationToken)
    {
        var ficha = await mediador.Send(consulta,cancellationToken);
        return ficha is null ? NotFound() : Ok(ficha);
    }

    private async Task<IActionResult> Escribir(Guid id, Func<Guid,IRequest<Guid>> comando, CancellationToken cancellationToken)
    {
        if (id==Guid.Empty) return BadRequest("Indica el UUID de la versión.");
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        try { return Ok(new { id = await mediador.Send(comando(actor),cancellationToken) }); }
        catch (PostgresException ex) when (ex.SqlState=="P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState=="22023") { return BadRequest(ex.MessageText); }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(ex.MessageText); }
    }
}
