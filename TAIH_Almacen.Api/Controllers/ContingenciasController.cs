using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Contingencia;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/contingencias")]
public sealed class ContingenciasController(ISender mediador) : ControllerBase
{
    public sealed record Partida([Required, StringLength(30)] string Articulo, [Required, StringLength(30)] string Ubicacion,
        [StringLength(40)] string? Lote, [Required] decimal? Cantidad, [Required] decimal? SaldoFinal);
    public sealed record Captura([Required, RegularExpression("^(RECEPCION|SALIDA)$")] string Tipo,
        [Required] DateTimeOffset? FechaFisica, Guid ResponsableFisico, [Required, StringLength(200)] string Contraparte,
        [Required, MinLength(1)] Partida[] Partidas);
    public sealed record Vinculo([Required, StringLength(20)] string FolioDigital);

    [HttpGet]
    [Authorize(Policy = "LeerContingencia")]
    public async Task<IActionResult> Consultar([FromQuery] string? folio, [FromQuery] bool conIncidencias,
        [FromQuery, Range(0,int.MaxValue)] int desplazamiento, CancellationToken cancellationToken)
        => Ok(await mediador.Send(new ConsultarContingencias(folio?.Trim(),conIncidencias,desplazamiento),cancellationToken));

    [HttpPut("{folio}")]
    [Authorize(Policy = "CapturarContingencia")]
    public async Task<IActionResult> Capturar([StringLength(80)] string folio, Captura datos, CancellationToken cancellationToken)
    {
        if (!ObtenerActor(out var actor)) return Forbid();
        if (datos.ResponsableFisico == Guid.Empty || datos.FechaFisica == DateTimeOffset.MinValue ||
            datos.Partidas.Any(p => p is null || !CantidadValida(p.Cantidad) || p.Cantidad == 0 || !CantidadValida(p.SaldoFinal)))
            return BadRequest("Indica el responsable físico, la fecha, cantidades positivas y saldos en unidades base.");
        var partidas = datos.Partidas.Select(p => new PartidaFisica(p.Articulo.Trim(),p.Ubicacion.Trim(),
            string.IsNullOrWhiteSpace(p.Lote) ? null : p.Lote.Trim(),p.Cantidad!.Value,p.SaldoFinal!.Value))
            .OrderBy(p => p.Articulo,StringComparer.Ordinal).ThenBy(p => p.Ubicacion,StringComparer.Ordinal)
            .ThenBy(p => p.Lote,StringComparer.Ordinal).ToArray();
        if (partidas.DistinctBy(p => (p.Articulo,p.Ubicacion,p.Lote)).Count()!=partidas.Length)
            return BadRequest("Consolida la cantidad por artículo, ubicación y lote antes de capturar.");
        var fisico = new DatosFisicos(datos.ResponsableFisico,datos.Contraparte.Trim(),partidas);
        try
        {
            var resultado = await mediador.Send(new CapturarContingencia(folio.Trim(),datos.Tipo,datos.FechaFisica!.Value,fisico,actor),cancellationToken);
            return resultado == "CAPTURADA" ? Ok(new { resultado }) : Conflict(new { resultado });
        }
        catch (PostgresException ex) when (ex.SqlState == "22023") { return BadRequest(ex.MessageText); }
    }

    [HttpPut("{folio}/conciliacion")]
    [Authorize(Policy = "ConciliarContingencia")]
    public async Task<IActionResult> Conciliar([StringLength(80)] string folio, Vinculo datos, CancellationToken cancellationToken)
    {
        if (!ObtenerActor(out var actor)) return Forbid();
        try
        {
            var resultado = await mediador.Send(new ConciliarContingencia(folio.Trim(),datos.FolioDigital.Trim(),actor),cancellationToken);
            return resultado == "CONCILIADA" ? Ok(new { resultado }) : Conflict(new { resultado });
        }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return NotFound(); }
    }

    private static bool CantidadValida(decimal? valor) =>
        valor is >= 0 and <= 9999999999.99m && decimal.Round(valor.Value,2)==valor.Value;

    private bool ObtenerActor(out Guid actor) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out actor) && actor!=Guid.Empty;
}
