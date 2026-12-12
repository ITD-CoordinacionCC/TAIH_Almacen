using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/reabasto/solicitudes")]
public sealed class SolicitudesReabastoController(ISender mediador, IConfiguration configuracion) : ControllerBase
{
    public sealed record Solicitud([Required, StringLength(80)] string Canal, DateTimeOffset LimiteRespuesta);
    public sealed record Respuesta([Required, RegularExpression("^(CONFIRMADA|RECHAZADA|SIN_RESPUESTA|CANCELADA)$")] string Tipo,
        [StringLength(120)] string? Referencia, decimal? CantidadConfirmada, [StringLength(500)] string? Motivo);

    [Authorize(Policy = "GestionarReabasto")]
    [HttpPut("materiales/{operacion:guid}")]
    public async Task<IActionResult> Enviar(Guid operacion, [FromQuery, Required] string unidad,
        PartidaReabasto[] partidas, CancellationToken cancellationToken)
    {
        if (operacion == Guid.Empty || partidas.Length == 0 ||
            partidas.Any(p => p is null || string.IsNullOrWhiteSpace(p.Clave) || p.Cantidad <= 0 ||
                p.Cantidad > 9999999999.99m || decimal.Round(p.Cantidad, 2) != p.Cantidad))
            return BadRequest("Selecciona materiales con cantidades positivas y hasta dos decimales.");
        if (partidas.DistinctBy(p => p.Clave).Count() != partidas.Length)
            return BadRequest("Cada material debe aparecer una sola vez.");
        var escenario = configuracion["Reabasto:EscenarioSimulado"] ?? "TOTAL";
        if (escenario is not ("TOTAL" or "PARCIAL" or "RECHAZO"))
            return Problem("El escenario de simulación configurado es inválido.");
        return await Escribir(unidad, usuario => new EnviarMateriales(operacion, usuario, escenario,
            partidas.OrderBy(p => p.Clave, StringComparer.Ordinal).ToArray()), cancellationToken);
    }

    [Authorize(Policy = "GestionarReabasto")]
    [HttpPut("por-propuesta/{propuestaId:guid}")]
    public Task<IActionResult> Solicitar(Guid propuestaId, [FromQuery, Required] string unidad,
        Solicitud datos, CancellationToken cancellationToken)
        => Escribir(unidad, usuario => new SolicitarReabasto(propuestaId, datos.Canal.Trim(), datos.LimiteRespuesta, usuario), cancellationToken);

    [Authorize(Policy = "GestionarReabasto")]
    [HttpPut("{folio}/respuestas/{operacion:guid}")]
    public Task<IActionResult> Responder(string folio, Guid operacion, [FromQuery, Required] string unidad,
        Respuesta datos, CancellationToken cancellationToken)
    {
        if (operacion == Guid.Empty) return Task.FromResult<IActionResult>(BadRequest("Indica un identificador de operación."));
        return Escribir(unidad, usuario => new RegistrarRespuestaReabasto(folio, operacion, datos.Tipo, datos.Referencia,
            datos.CantidadConfirmada, datos.Motivo, usuario), cancellationToken);
    }

    [Authorize(Policy = "ConsultarReabasto")]
    [HttpGet("{folio}")]
    public async Task<IActionResult> Consultar(string folio, [FromQuery, Required] string unidad, CancellationToken cancellationToken)
    {
        if (!UnidadValida(unidad)) return BadRequest("La unidad no corresponde a la base configurada.");
        var materiales = await mediador.Send(new ConsultarMateriales(folio), cancellationToken);
        if (materiales.HasValue) return Ok(materiales.Value);
        var ficha = await mediador.Send(new ConsultarSeguimientoReabasto(folio), cancellationToken);
        return ficha is null ? NotFound() : Ok(ficha);
    }

    private bool UnidadValida(string unidad) => string.Equals(unidad, configuracion["Inventario:UnidadMedica"], StringComparison.Ordinal);

    private async Task<IActionResult> Escribir(string unidad, Func<Guid,IRequest<string>> comando, CancellationToken cancellationToken)
    {
        if (!UnidadValida(unidad)) return BadRequest("La unidad no corresponde a la base configurada.");
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario)
            || usuario == Guid.Empty) return Forbid();
        try { return Ok(new { folio = await mediador.Send(comando(usuario), cancellationToken) }); }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(ex.MessageText); }
    }
}
