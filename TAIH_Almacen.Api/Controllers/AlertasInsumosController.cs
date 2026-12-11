using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Route("api/alertas-insumos")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlertasInsumosController(ISender mediador) : ControllerBase
{
    public sealed record Acuse(Guid PersonalUuid);
    [HttpGet]
    [Authorize(Policy="ConsultarAlertasUrgencias")]
    public async Task<IActionResult> Leer([FromQuery] string moduloDestino="URG",
        [FromQuery] string estado="PENDIENTE",CancellationToken cancellationToken=default)
    {
        if(moduloDestino!="URG" || estado!="PENDIENTE")
            return BadRequest("Admite moduloDestino=URG y estado=PENDIENTE.");
        return Ok(await mediador.Send(new LeerAlertasUrgencias(),cancellationToken));
    }
    [HttpPost("{id:guid}/acuse")]
    [Authorize(Policy="AcusarAlertasUrgencias")]
    public async Task<IActionResult> Acusar(Guid id,Acuse datos,CancellationToken cancellationToken)
    {
        if(!Guid.TryParse(User.FindFirstValue("personalUuid"),out var personal)
            || personal==Guid.Empty || personal!=datos.PersonalUuid) return Forbid();
        try
        {
            await mediador.Send(new AcusarAlertaUrgencias(id,personal),cancellationToken);
            return NoContent();
        }
        catch(PostgresException ex) when(ex.SqlState=="P0002"){return NotFound();}
    }
}
