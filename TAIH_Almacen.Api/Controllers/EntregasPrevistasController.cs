using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosEntregaPrevista([Required, StringLength(60)] string Referencia, Guid? ProveedorId, DateTimeOffset PrevistaPara, [Required, MinLength(1)] IReadOnlyList<PartidaPrevista> Partidas);

[ApiController]
[Authorize(Policy = "GestionarRecepcion")]
[Route("api/entregas-previstas")]
public sealed class EntregasPrevistasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(DatosEntregaPrevista datos, CancellationToken cancelacion)
    {
        if (datos.PrevistaPara == default || datos.Partidas.Any(p => p is null || p.ArticuloId == Guid.Empty || p.Cantidad <= 0 || p.Cantidad > 9999999999.99m || decimal.Round(p.Cantidad, 2) != p.Cantidad) || datos.Partidas.Select(p => p.ArticuloId).Distinct().Count() != datos.Partidas.Count)
            return BadRequest("Las partidas deben tener art?culos distintos y cantidades positivas con hasta dos decimales; la fecha es obligatoria.");
        var resultado = await mediador.Send(new RegistrarEntregaPrevista(datos.Referencia, datos.ProveedorId, datos.PrevistaPara, datos.Partidas), cancelacion);
        if (resultado.Conflicto) return Conflict(new { mensaje = resultado.Motivo, excepcionId = resultado.ExcepcionId });
        return StatusCode(resultado.Creada ? 201 : 200, new { resultado.Id });
    }

    [HttpGet("{referencia}")]
    public async Task<ActionResult<EntregaPrevista>> Consultar(string referencia, CancellationToken cancelacion)
    {
        var entrega = await mediador.Send(new ConsultarEntregaPrevista(referencia), cancelacion);
        return entrega is null ? NotFound() : Ok(entrega);
    }
}
