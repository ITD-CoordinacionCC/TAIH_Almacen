using System.Security.Claims;
using System.Text.Json.Serialization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosApertura(string Folio, DateTimeOffset Corte, [property: JsonRequired] decimal TotalActa,
    IReadOnlyList<PartidaApertura> Partidas);

[ApiController]
[Route("api/aperturas")]
public sealed class AperturasController(ISender mediador) : ControllerBase
{
    [Authorize(Policy = "ImportarApertura")]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Importar(Guid id, DatosApertura datos, CancellationToken cancellationToken)
    {
        if (!Identificar(out var usuario)) return Forbid();
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(datos.Folio) || datos.Folio.Length > 60 ||
            datos.Corte == default || datos.TotalActa < 0 || datos.Partidas is null || datos.Partidas.Count == 0 ||
            datos.Partidas.Any(p => p is null)) return BadRequest("Revisa el folio, corte, total y partidas del acta.");
        try
        {
            var revision = await mediador.Send(new ImportarApertura(id, datos.Folio.Trim(), datos.Corte,
                datos.TotalActa, datos.Partidas, usuario), cancellationToken);
            return Ok(revision);
        }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }

    [Authorize(Policy = "ConfirmarApertura")]
    [HttpPost("{id:guid}/confirmacion")]
    public async Task<IActionResult> Confirmar(Guid id, CancellationToken cancellationToken)
    {
        if (!Identificar(out var usuario)) return Forbid();
        try { return Ok(await mediador.Send(new ConfirmarApertura(id, usuario), cancellationToken)); }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        { return Conflict("Ya existe una apertura para ese folio o saldo."); }
    }

    private bool Identificar(out Guid usuario) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? User.FindFirstValue("sub"), out usuario) && usuario != Guid.Empty;
}
