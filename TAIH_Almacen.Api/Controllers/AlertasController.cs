using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/alertas")]
public sealed class AlertasController(ISender mediador) : ControllerBase
{
    public sealed record Incidencia([Required, RegularExpression("^(VENCIMIENTO|DESABASTO|RESGUARDO|INTEGRACION)$")] string Tipo,
        [Required, StringLength(160)] string ClaveEvento, [Required, StringLength(200)] string Ambito,
        Guid Responsable, DateTimeOffset? EscalarEn);
    public sealed record Cierre([Required, StringLength(1000)] string Resolucion);

    [HttpGet]
    [Authorize(Policy = "LeerAlertas")]
    public async Task<IActionResult> Consultar([FromQuery] Guid? id, [FromQuery] bool incluirResueltas, CancellationToken cancellationToken)
        => Ok(await mediador.Send(new ConsultarAlertas(id, incluirResueltas || id.HasValue), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "GestionarAlertas")]
    public async Task<IActionResult> Publicar(Incidencia datos, CancellationToken cancellationToken)
    {
        if (!ObtenerActor(out var actor)) return Forbid();
        if (datos.Responsable == Guid.Empty) return BadRequest("Indica el responsable de turno.");
        var id = await mediador.Send(new PublicarAlerta(datos.Tipo, datos.ClaveEvento.Trim(), datos.Ambito.Trim(),
            datos.Responsable, actor, datos.EscalarEn), cancellationToken);
        return Ok(new { id });
    }

    [HttpPut("{id:guid}/acuse")]
    [Authorize(Policy = "GestionarAlertas")]
    public Task<IActionResult> Acusar(Guid id, CancellationToken cancellationToken) => Atender(id, null, cancellationToken);

    [HttpPut("{id:guid}/resolucion")]
    [Authorize(Policy = "GestionarAlertas")]
    public Task<IActionResult> Resolver(Guid id, Cierre cierre, CancellationToken cancellationToken) =>
        Atender(id, cierre.Resolucion.Trim(), cancellationToken);

    private async Task<IActionResult> Atender(Guid id, string? resolucion, CancellationToken cancellationToken)
    {
        if (!ObtenerActor(out var actor)) return Forbid();
        try
        {
            await mediador.Send(new AtenderAlerta(id, actor, resolucion), cancellationToken);
            return NoContent();
        }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == "42501") { return Forbid(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(ex.MessageText); }
    }

    private bool ObtenerActor(out Guid actor) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out actor) && actor != Guid.Empty;
}
