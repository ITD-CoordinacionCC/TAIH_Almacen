using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosCuarentena(Guid OperacionId, Guid ExistenciaId, decimal Cantidad, string Motivo, string Evidencia);

[ApiController]
[Route("api/cuarentenas")]
[Authorize(Policy="GestionarCuarentena")]
public sealed class CuarentenasController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(DatosCuarentena datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out var actor) || actor==Guid.Empty)
            return Forbid();
        if (datos.OperacionId==Guid.Empty || datos.ExistenciaId==Guid.Empty || datos.Cantidad<=0 ||
            decimal.Round(datos.Cantidad,2)!=datos.Cantidad || string.IsNullOrWhiteSpace(datos.Motivo) || string.IsNullOrWhiteSpace(datos.Evidencia))
            return BadRequest("Se requiere existencia, cantidad positiva, motivo y evidencia.");
        try
        {
            var bloqueado=await mediador.Send(new SolicitarCuarentena(datos.OperacionId,datos.ExistenciaId,datos.Cantidad,
                datos.Motivo,datos.Evidencia,actor),ct);
            var resultado=new { datos.OperacionId, bloqueado, estado=bloqueado ? "EN_CUARENTENA" : "PENDIENTE_REVISION_RESERVAS" };
            return bloqueado ? Ok(resultado) : Conflict(resultado);
        }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
}
