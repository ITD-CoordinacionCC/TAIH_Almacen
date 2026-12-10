using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosPreparacionTransferencia(Guid OperacionId, Guid OrigenId, Guid DestinoId,
    DateTimeOffset VigenteHasta, IReadOnlyList<PartidaTransferencia>? Partidas);

[ApiController]
[Route("api/transferencias-internas")]
public sealed class TransferenciasInternasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = "AutorizarTransferencia")]
    public async Task<IActionResult> Preparar(DatosPreparacionTransferencia datos, CancellationToken ct)
    {
        if (!TryIdentificarOperador(out var operador))
            return Unauthorized();

        if (datos.OperacionId == Guid.Empty || datos.OrigenId == Guid.Empty || datos.DestinoId == Guid.Empty ||
            datos.OrigenId == datos.DestinoId || datos.VigenteHasta <= DateTimeOffset.UtcNow ||
            datos.Partidas is not { Count: > 0 } partidas ||
            partidas.Any(p => p is null || p.ExistenciaId == Guid.Empty || p.Cantidad <= 0 ||
                p.Cantidad > 9999999999.99m || decimal.Round(p.Cantidad, 2) != p.Cantidad) ||
            partidas.Select(p => p.ExistenciaId).Distinct().Count() != partidas.Count)
            return BadRequest(new { mensaje = "Indica origen, destino, vigencia y partidas validas." });

        try
        {
            return Ok(await mediador.Send(new PrepararTransferencia(datos.OperacionId, datos.OrigenId,
                datos.DestinoId, datos.VigenteHasta, operador, partidas), ct));
        }
        catch (TransferenciaInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    [HttpPost("{transferenciaId:guid}/despacho")]
    [Authorize(Policy = "DespacharTransferencia")]
    public async Task<IActionResult> Despachar(Guid transferenciaId, CancellationToken ct)
    {
        if (!TryIdentificarOperador(out var operador))
            return Unauthorized();

        try
        {
            var resultado = await mediador.Send(new DespacharTransferencia(transferenciaId, operador), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (TransferenciaInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    [HttpPost("{transferenciaId:guid}/recepcion")]
    [Authorize(Policy = "RecibirTransferencia")]
    public async Task<IActionResult> Recibir(Guid transferenciaId, [FromBody] IReadOnlyList<PartidaRecibidaTransferencia> partidas,
        CancellationToken ct)
    {
        if (!TryIdentificarOperador(out var operador))
            return Unauthorized();

        if (partidas is not { Count: > 0 } ||
            partidas.Any(p => p is null || p.ArticuloId == Guid.Empty || p.LoteId == Guid.Empty ||
                p.CantidadAceptada < 0 || p.CantidadAceptada > 9999999999.99m ||
                decimal.Round(p.CantidadAceptada, 2) != p.CantidadAceptada || p.Observacion?.Length > 500) ||
            partidas.Select(p => (p.ArticuloId, p.LoteId)).Distinct().Count() != partidas.Count)
            return BadRequest(new { mensaje = "Indica partidas distintas y cantidades aceptadas validas." });

        try
        {
            var resultado = await mediador.Send(new RecibirTransferencia(transferenciaId, operador, partidas), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (TransferenciaInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    private bool TryIdentificarOperador(out Guid operador)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out operador)
            && operador != Guid.Empty;
}