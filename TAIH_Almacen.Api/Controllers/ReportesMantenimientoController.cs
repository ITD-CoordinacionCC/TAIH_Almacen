using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/reportes-mantenimiento")]
public sealed class ReportesMantenimientoController(ISender mediador) : ControllerBase
{
    public sealed record DatosResolucion(bool? EquipoDisponible, string Resolucion);

    [HttpGet]
    [Authorize(Policy = "ResolverFallaPiso")]
    public async Task<IActionResult> ListarAbiertas([Range(0, int.MaxValue)] int desplazamiento = 0,
        CancellationToken ct = default) =>
        Ok(await mediador.Send(new ListarFallasPisoAbiertas(desplazamiento), ct));

    [HttpPost]
    [Authorize(Policy = "RegistrarFallaPiso")]
    public async Task<IActionResult> Registrar(FallaPiso datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("area_id"), out var area) || area == Guid.Empty)
            return Forbid();

        var resultado = await mediador.Send(new RegistrarFallaPiso(area, datos), ct);
        return resultado.Estado switch
        {
            EstadoOperacionReporte.Aplicada => CreatedAtAction(nameof(Consultar),
                new { folio = resultado.Reporte!.Folio }, resultado.Reporte),
            EstadoOperacionReporte.Repetida => Ok(resultado.Reporte),
            EstadoOperacionReporte.Invalida => BadRequest(new { mensaje = "Verifique los datos del reporte." }),
            _ => Conflict(new { mensaje = "El área no está habilitada o ya se usó la referencia con otros datos." })
        };
    }

    [HttpGet("{folio}")]
    [Authorize(Policy = "ConsultarFallaPiso")]
    public async Task<IActionResult> Consultar(string folio, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("area_id"), out var area) || area == Guid.Empty)
            return Forbid();

        var reporte = await mediador.Send(new ConsultarFallaPiso(area, folio), ct);
        return reporte is null ? NotFound() : Ok(reporte);
    }

    [HttpPatch("{folio}/resolucion")]
    [Authorize(Policy = "ResolverFallaPiso")]
    public async Task<IActionResult> Resolver(string folio, DatosResolucion datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var responsable))
            return Forbid();
        if (datos.EquipoDisponible is not bool disponible)
            return BadRequest(new { mensaje = "Indique si el equipo quedó disponible." });

        var resultado = await mediador.Send(new ResolverFallaPiso(folio, responsable, disponible, datos.Resolucion), ct);
        return resultado.Estado switch
        {
            EstadoOperacionReporte.Aplicada => Ok(resultado.Reporte),
            EstadoOperacionReporte.NoEncontrada => NotFound(),
            EstadoOperacionReporte.Invalida => BadRequest(new { mensaje = "Indique una resolución válida." }),
            _ => Conflict(new { mensaje = "El reporte ya tiene una resolución." })
        };
    }
}
