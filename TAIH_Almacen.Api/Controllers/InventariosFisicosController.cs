using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/inventarios-fisicos")]
public sealed class InventariosFisicosController(ISender mediador) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy="PlanificarInventario")]
    public async Task<IActionResult> Planificar(PlanInventarioFisico plan,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(plan.Id==Guid.Empty || plan.ResponsableId==Guid.Empty || plan.ProgramadoPara==default ||
            string.IsNullOrWhiteSpace(plan.Folio) || plan.Folio.Length>20 ||
            plan.Tipo is not ("GENERAL" or "CICLICO" or "SELECTIVO") ||
            plan.Ubicaciones is null || plan.Ubicaciones.Count==0 || plan.Ubicaciones.Contains(Guid.Empty) ||
            plan.Articulos is null || plan.Articulos.Contains(Guid.Empty) ||
            plan.Contadores is null || plan.Contadores.Count==0 || plan.Contadores.Contains(Guid.Empty))
            return BadRequest("Indique folio, tipo, calendario, zonas, responsable y contadores.");
        try
        {
            var id=await mediador.Send(new PlanificarInventarioFisico(plan,usuario),ct);
            return Ok(new { id });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpPost("{id:guid}/apertura")]
    [Authorize(Policy="AbrirInventario")]
    public async Task<IActionResult> Abrir(Guid id,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(id==Guid.Empty) return BadRequest("Indique inventario.");
        try { return Ok(new { id=await mediador.Send(new AbrirInventarioFisico(id,usuario),ct) }); }
        catch(PostgresException ex) when(ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet("{id:guid}")]
    [Authorize(Policy="ConsultarInventario")]
    public async Task<IActionResult> Consultar(Guid id,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarInventarioFisico(id),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
    private bool TryUsuario(out Guid usuario)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out usuario) && usuario!=Guid.Empty;
}
