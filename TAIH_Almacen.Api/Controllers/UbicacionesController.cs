using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosUbicacion(
    [Required, RegularExpression("CENTRAL|SUBALMACEN")] string Almacen,
    Guid? AreaId,
    [Required, StringLength(30)] string Clave,
    [StringLength(150)] string? Descripcion,
    [Required, RegularExpression("AMBIENTE|REFRIGERADO|CONTROLADO|INFLAMABLE")] string Condicion);

[ApiController]
[Authorize(Policy = "GestionarUbicaciones")]
[Route("api/ubicaciones")]
public sealed class UbicacionesController(ISender mediador) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Registrar(DatosUbicacion datos, CancellationToken cancelacion)
    {
        var id = await mediador.Send(new RegistrarUbicacion(datos.Almacen, datos.AreaId, datos.Clave, datos.Descripcion, datos.Condicion), cancelacion);
        return id is null ? Conflict(new { mensaje = "La clave ya existe." }) : StatusCode(201, new { id });
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Ubicacion>>> Consultar([FromQuery] string? almacen, CancellationToken cancelacion)
        => Ok(await mediador.Send(new ConsultarUbicaciones(almacen), cancelacion));
}
