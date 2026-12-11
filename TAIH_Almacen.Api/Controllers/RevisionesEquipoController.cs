using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize(Policy="RevisarEquipoDevuelto")]
[Route("api/revisiones-equipo")]
public sealed class RevisionesEquipoController(ISender mediador) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Listar([Range(0,int.MaxValue)] int desplazamiento=0,CancellationToken ct=default)
        =>Ok(await mediador.Send(new ListarEquiposPendientesRevision(desplazamiento),ct));

    [HttpPost("{equipoId:guid}")]
    public async Task<IActionResult> Registrar(Guid equipoId,DictamenEquipo datos,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue("sub"),out var actor)||actor==Guid.Empty)return Forbid();
        try{return Ok(await mediador.Send(new RegistrarRevisionEquipo(equipoId,datos,actor),ct));}
        catch(PrestamoEquipoException ex){return StatusCode(ex.Estado,new {mensaje=ex.Message});}
    }
}
