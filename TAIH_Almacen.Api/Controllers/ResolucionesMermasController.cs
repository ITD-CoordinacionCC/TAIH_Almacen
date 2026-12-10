using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosBajaMerma(string Evidencia);
public sealed record DatosDisposicionMerma(string Disposicion, string Constancia);

[ApiController]
[Route("api/mermas")]
public sealed class ResolucionesMermasController(ISender mediador) : ControllerBase
{
    [HttpPost("{id:guid}/autorizacion")]
    [Authorize(Policy = "AutorizarBaja")]
    public Task<IActionResult> Autorizar(Guid id, DatosBajaMerma datos, CancellationToken ct)
        => Resolver(id, datos.Evidencia, null, ct);

    [HttpPost("{id:guid}/disposicion")]
    [Authorize(Policy = "RegistrarDisposicion")]
    public Task<IActionResult> Disponer(Guid id, DatosDisposicionMerma datos, CancellationToken ct)
    {
        var disposicion = datos.Disposicion?.Trim().ToUpperInvariant();
        if (disposicion is not ("RPBI" or "RESIDUO_MUNICIPAL" or "DEVOLUCION_PROVEEDOR" or "DESTRUCCION" or "RECICLAJE"))
            return Task.FromResult<IActionResult>(BadRequest(new { mensaje = "Selecciona una disposicion valida." }));

        return Resolver(id, datos.Constancia, disposicion, ct);
    }

    private async Task<IActionResult> Resolver(Guid id, string evidencia, string? disposicion, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();
        if (string.IsNullOrWhiteSpace(evidencia) || evidencia.Length > 500)
            return BadRequest(new { mensaje = "Indica una referencia de evidencia de hasta 500 caracteres." });

        try
        {
            var estado = await mediador.Send(new ResolverMerma(id, operador, evidencia.Trim(), disposicion), ct);
            return estado is null ? NotFound() : Ok(estado);
        }
        catch (MermaInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }
}