using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/solicitudes-equipo")]
public sealed class SolicitudesEquipoController(ISender mediador) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy="ConsultarEquipo")]
    public Task<IActionResult> Listar([FromQuery] string estado="PENDIENTES",[FromQuery] string? q=null,
        [FromQuery] int pagina=1,[FromQuery] int tamano=20,CancellationToken ct=default)=>Ejecutar(async()=>
    {
        if(estado is not ("PENDIENTES" or "TODAS" or "SOLICITADO" or "AUTORIZADO" or "ENTREGADO"
            or "ENTREGADO_PARCIAL" or "DEVUELTO_PARCIAL" or "DEVUELTO" or "RECHAZADO" or "CANCELADO" or "EN_PRESTAMO" or "VENCIDOS")
            || q?.Length>100 || pagina is <1 or >100000 || tamano is <1 or >100)
            return BadRequest(new {mensaje="Indica filtros y paginacion validos."});
        return Ok(await mediador.Send(new ListarPrestamos(estado,q?.Trim(),pagina,tamano,Ambito()),ct));
    });

    [HttpGet("capacidades")]
    public IActionResult Capacidades()=>Ok(new
    {
        consultar=User.HasClaim("permiso","almacen.equipos.seguimiento")||User.HasClaim("permiso","almacen.equipos.seguimiento.global"),
        autorizar=User.HasClaim("permiso","almacen.equipos.autorizar"),
        entregar=User.HasClaim("permiso","almacen.equipos.entregar"),
        devolver=User.HasClaim("permiso","almacen.equipos.devolver"),
        cancelar=User.HasClaim("permiso","almacen.equipos.cancelar")
    });

    [HttpGet("ubicaciones-devolucion")]
    [Authorize(Policy="DevolverEquipo")]
    public Task<IActionResult> Ubicaciones(CancellationToken ct)=>Ejecutar(async()=>
        Ok(await mediador.Send(new ConsultarUbicacionesRetorno(),ct)));

    [HttpPost]
    [Authorize(Policy="SolicitarEquipo")]
    public Task<IActionResult> Crear(SolicitudEquipo datos, CancellationToken ct) => Ejecutar(async () =>
    {
        var resultado=await mediador.Send(new CrearSolicitudEquipo(datos,Area(),Actor()),ct);
        return resultado.Creada
            ? CreatedAtAction(nameof(Consultar),new {folio=resultado.Solicitud.FolioSolicitud},resultado.Solicitud)
            : Ok(resultado.Solicitud);
    });

    [HttpGet("{folio}")]
    [Authorize(Policy="ConsultarEquipo")]
    public Task<IActionResult> Consultar(string folio, CancellationToken ct) => Ejecutar(async () =>
    {
        var resultado=await mediador.Send(new ConsultarSolicitudEquipo(folio,Ambito()),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    });

    [HttpPatch("{folio}/evaluacion")]
    [Authorize(Policy="AutorizarEquipo")]
    public Task<IActionResult> Evaluar(string folio, EvaluacionEquipo datos, CancellationToken ct) => Ejecutar(async () =>
        Ok(await mediador.Send(new EvaluarSolicitudEquipo(folio,datos,Actor()),ct)));

    [HttpPost("{folio}/entregas")]
    [Authorize(Policy="EntregarEquipo")]
    public Task<IActionResult> Entregar(string folio, EntregaEquipo datos, CancellationToken ct) => Ejecutar(async () =>
        Ok(await mediador.Send(new EntregarSolicitudEquipo(folio,datos,Actor()),ct)));

    [HttpPost("{folio}/devoluciones")]
    [Authorize(Policy="DevolverEquipo")]
    public Task<IActionResult> Devolver(string folio, DevolucionEquipo datos, CancellationToken ct) => Ejecutar(async () =>
        Ok(await mediador.Send(new DevolverSolicitudEquipo(folio,datos,Actor()),ct)));

    [HttpPost("{folio}/cancelacion")]
    [Authorize(Policy="CancelarEquipo")]
    public Task<IActionResult> Cancelar(string folio, CancelacionEquipo datos, CancellationToken ct) => Ejecutar(async () =>
        Ok(await mediador.Send(new CancelarSolicitudEquipo(folio,datos,Ambito(),Actor()),ct)));

    private Guid Actor()
    {
        var valor=User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if(User.HasClaim("rol","SERVICIO"))
        {
            if(!User.HasClaim("almacen_modulo_origen","TS"))
                throw new PrestamoEquipoException("La cuenta no corresponde a Trabajo Social.",403);
            valor=User.FindFirstValue("almacen_solicitante");
        }
        return Guid.TryParse(valor,out var id) && id!=Guid.Empty
            ? id : throw new PrestamoEquipoException("El token debe identificar al solicitante con UUID.",401);
    }
    private Guid Area() => Guid.TryParse(User.FindFirstValue("area_id"),out var id) && id!=Guid.Empty
        ? id : throw new PrestamoEquipoException("El token debe identificar el area.",403);
    private Guid? Ambito() => User.HasClaim("permiso","almacen.equipos.seguimiento.global") ? null : Area();
    private async Task<IActionResult> Ejecutar(Func<Task<IActionResult>> accion)
    {
        try { return await accion(); }
        catch(PrestamoEquipoException ex) { return StatusCode(ex.Estado,new {mensaje=ex.Message}); }
    }
}
