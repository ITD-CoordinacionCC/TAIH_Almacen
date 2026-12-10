using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/inspecciones-resguardo")]
[Authorize(Policy="InspeccionarResguardo")]
public sealed class InspeccionesResguardoController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(MedicionResguardo datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var actor) || actor == Guid.Empty)
            return Forbid();
        if (datos.UbicacionId == Guid.Empty || datos.EquipoDisponible is null ||
            datos.Humedad is < 0 or > 100 || datos.Temperatura is < -9999.99m or > 9999.99m ||
            decimal.Round(datos.Humedad ?? 0,2) != (datos.Humedad ?? 0) ||
            decimal.Round(datos.Temperatura ?? 0,2) != (datos.Temperatura ?? 0))
            return BadRequest("Revise la zona, disponibilidad del equipo y precision de las mediciones.");
        try
        {
            var id = await mediador.Send(new RegistrarInspeccion(datos, actor),ct);
            return CreatedAtAction(nameof(Consultar),new { id },new { id });
        }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Consultar(Guid id,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarInspeccion(id),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
}
