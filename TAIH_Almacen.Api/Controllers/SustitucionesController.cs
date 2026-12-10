using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosPropuestaSustitucion(Guid PartidaId, Guid EquivalenciaId, int Presentaciones);
public sealed record DatosDecisionSustitucion(bool? Aceptada, string Evidencia, string? Motivo);

public sealed record DatosDespachoSustitucion(Guid OperacionId, Guid ExistenciaId);

[ApiController]
[Route("api/sustituciones")]
public sealed class SustitucionesController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = "GestionarSustitucion")]
    public async Task<IActionResult> Proponer(DatosPropuestaSustitucion datos, CancellationToken ct)
    {
        if (!Identificar(out var operador))
            return Unauthorized();
        if (datos.PartidaId == Guid.Empty || datos.EquivalenciaId == Guid.Empty || datos.Presentaciones <= 0)
            return BadRequest();

        try
        {
            var id = await mediador.Send(new ProponerSustitucion(datos.PartidaId, datos.EquivalenciaId,
                datos.Presentaciones, operador), ct);
            return StatusCode(201, new { id, estado = "PENDIENTE_DE_CONFORMIDAD" });
        }
        catch (PostgresException ex) when (ex.SqlState is "P0001" or "23505")
        {
            return Conflict(new { mensaje = ex.SqlState == "23505"
                ? "La partida ya tiene una propuesta activa." : ex.MessageText });
        }
    }

    [HttpPost("{id:guid}/conformidad")]
    [Authorize(Policy = "GestionarSustitucion")]
    public Task<IActionResult> Conformidad(Guid id, DatosDecisionSustitucion datos, CancellationToken ct)
        => Decidir(id, "AREA", datos, ct);

    [HttpPost("{id:guid}/dictamen")]
    [Authorize(Policy = "DictaminarSustitucion")]
    public Task<IActionResult> Dictamen(Guid id, DatosDecisionSustitucion datos, CancellationToken ct)
        => Decidir(id, "DICTAMEN", datos, ct);

    private async Task<IActionResult> Decidir(Guid id, string etapa, DatosDecisionSustitucion datos, CancellationToken ct)
    {
        if (!Identificar(out var operador))
            return Unauthorized();
        if (datos.Aceptada is not bool aceptada || string.IsNullOrWhiteSpace(datos.Evidencia) ||
            datos.Evidencia.Length > 500 || datos.Motivo?.Length > 500 ||
            (!aceptada && string.IsNullOrWhiteSpace(datos.Motivo)))
            return BadRequest();

        try
        {
            var estado = await mediador.Send(new DecidirSustitucion(id, etapa, aceptada, datos.Evidencia.Trim(),
                datos.Motivo?.Trim(), operador), ct);
            return estado is null ? NotFound() : Ok(new { id, estado });
        }
        catch (PostgresException ex) when (ex.SqlState == "P0001")
        {
            return Conflict(new { mensaje = ex.MessageText });
        }
    }

    [HttpPost("{id:guid}/despacho")]
    [Authorize(Policy = "ConfirmarSalida")]
    public async Task<IActionResult> Despachar(Guid id, DatosDespachoSustitucion datos, CancellationToken ct)
    {
        if (!Identificar(out var operador))
            return Unauthorized();
        if (datos.OperacionId == Guid.Empty || datos.ExistenciaId == Guid.Empty)
            return BadRequest();
        try
        {
            var comprobante = await mediador.Send(new SurtirSustitucion(id, datos.OperacionId, datos.ExistenciaId, operador), ct);
            return comprobante is null ? NotFound() : Ok(comprobante.Value);
        }
        catch (PostgresException ex) when (ex.SqlState is "P0001" or "23505")
        {
            return Conflict(new { mensaje = ex.SqlState == "23505" ? "La operacion o folio ya existe." : ex.MessageText });
        }
    }

    private bool Identificar(out Guid operador)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out operador)
            && operador != Guid.Empty;
}