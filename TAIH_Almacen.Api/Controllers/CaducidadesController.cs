using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/caducidades")]
[Authorize(Policy="EvaluarCaducidades")]
public sealed class CaducidadesController(ISender mediador) : ControllerBase
{
    [HttpPost("evaluaciones")]
    public async Task<IActionResult> Evaluar(CancellationToken ct)
    {
        try { return Ok(new { alertasGeneradas = await mediador.Send(new EvaluarCaducidades(),ct) }); }
        catch (PostgresException ex) when (ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
}
