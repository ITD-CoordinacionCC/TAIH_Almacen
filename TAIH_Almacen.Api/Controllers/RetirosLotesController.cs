using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosRetiroLote(string Motivo);

[ApiController]
[Authorize(Policy = "RetirarLote")]
[Route("api/lotes")]
public sealed class RetirosLotesController(ISender mediador) : ControllerBase
{
    [HttpPost("{loteId:guid}/retiro")]
    public async Task<IActionResult> Iniciar(Guid loteId, DatosRetiroLote datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();
        if (string.IsNullOrWhiteSpace(datos.Motivo) || datos.Motivo.Length > 500)
            return BadRequest(new { mensaje = "Indica el motivo del retiro." });

        var resultado = await mediador.Send(new IniciarRetiroLote(loteId, operador, datos.Motivo.Trim()), ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }

    [HttpGet("{loteId:guid}/retiro")]
    public Task<IActionResult> Consultar(Guid loteId, CancellationToken ct)
        => Gestionar(loteId, null, null, ct);

    [HttpPost("{loteId:guid}/retiro/confirmaciones")]
    public Task<IActionResult> Confirmar(Guid loteId, ConfirmarDestinoRetiro datos, CancellationToken ct)
    {
        if (datos.PartidaSalidaId == Guid.Empty || !CantidadValida(datos.Localizada) ||
            !CantidadValida(datos.Utilizada) || !EvidenciaValida(datos.Evidencia))
            return Task.FromResult<IActionResult>(BadRequest(new { mensaje = "Indica partida, cantidades y evidencia validas." }));
        return Gestionar(loteId, datos, null, ct);
    }

    [HttpPost("{loteId:guid}/retiro/cierre")]
    public Task<IActionResult> Cerrar(Guid loteId, DatosCierreRetiro datos, CancellationToken ct)
        => EvidenciaValida(datos.Evidencia)
            ? Gestionar(loteId, null, datos.Evidencia, ct)
            : Task.FromResult<IActionResult>(BadRequest(new { mensaje = "Indica la evidencia del cierre." }));

    private async Task<IActionResult> Gestionar(Guid loteId, ConfirmarDestinoRetiro? confirmacion,
        string? evidencia, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();
        try
        {
            var resultado = await mediador.Send(new GestionarRetiroLote(loteId, operador, confirmacion, evidencia), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (RetiroInvalidoException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    private static bool CantidadValida(decimal cantidad)
        => cantidad >= 0 && cantidad <= 9999999999.99m && decimal.Round(cantidad, 2) == cantidad;

    private static bool EvidenciaValida(string evidencia)
        => !string.IsNullOrWhiteSpace(evidencia) && evidencia.Length <= 500;
}

public sealed record DatosCierreRetiro(string Evidencia);