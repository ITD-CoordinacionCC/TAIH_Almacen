using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosDevolucionInterna(Guid OperacionId, Guid PartidaSalidaId, decimal Cantidad,
    string Condicion, string Motivo, string Resolucion);

[ApiController]
[Authorize(Policy = "RegistrarDevolucion")]
[Route("api/devoluciones-internas")]
public sealed class DevolucionesInternasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(DatosDevolucionInterna datos, CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();

        var condicion = datos.Condicion?.Trim().ToUpperInvariant();
        var resolucion = datos.Resolucion?.Trim().ToUpperInvariant();
        if (datos.OperacionId == Guid.Empty || datos.PartidaSalidaId == Guid.Empty ||
            datos.Cantidad <= 0 || datos.Cantidad > 9999999999.99m || decimal.Round(datos.Cantidad, 2) != datos.Cantidad ||
            condicion is not ("SELLADO" or "ABIERTO" or "DANADO" or "NO_VERIFICADO") ||
            resolucion is not ("REINTEGRO" or "CUARENTENA" or "MERMA") ||
            string.IsNullOrWhiteSpace(datos.Motivo) || datos.Motivo.Length > 200)
            return BadRequest(new { mensaje = "Indica partida, cantidad, condicion, motivo y resolucion validos." });

        try
        {
            var resultado = await mediador.Send(new RegistrarDevolucionInterna(datos.OperacionId,
                datos.PartidaSalidaId, operador, datos.Cantidad, condicion, datos.Motivo.Trim(), resolucion), ct);
            return resultado is null ? NotFound() : Ok(resultado);
        }
        catch (DevolucionInvalidaException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }
}