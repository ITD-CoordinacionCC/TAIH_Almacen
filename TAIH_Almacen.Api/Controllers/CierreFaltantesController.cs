using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosCierreFaltante(string Motivo);

[ApiController]
[Authorize(Policy = "CerrarFaltante")]
[Route("api/solicitudes-insumos/{solicitudId:guid}/partidas")]
public sealed class CierreFaltantesController(ISender mediador) : ControllerBase
{
    [HttpPost("{partidaId:guid}/cierre-faltante")]
    public async Task<IActionResult> Cerrar(Guid solicitudId, Guid partidaId, DatosCierreFaltante datos,
        CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(usuario, out var operador) || operador == Guid.Empty)
            return Unauthorized();
        if (solicitudId == Guid.Empty || partidaId == Guid.Empty ||
            string.IsNullOrWhiteSpace(datos.Motivo) || datos.Motivo.Length > 500)
            return BadRequest();

        try
        {
            var cierre = await mediador.Send(new CerrarFaltanteSolicitud(solicitudId, partidaId, operador,
                datos.Motivo.Trim()), ct);
            return cierre is null ? NotFound() : Ok(cierre.Value);
        }
        catch (PostgresException ex) when (ex.SqlState == "P0001")
        {
            return Conflict(new { mensaje = ex.MessageText });
        }
    }
}