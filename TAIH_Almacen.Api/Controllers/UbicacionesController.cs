using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Npgsql;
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
    [Required, RegularExpression("AMBIENTE|REFRIGERADO|CONTROLADO|INFLAMABLE")] string Condicion,
    [StringLength(30)] string Zona = "SIN-ASIGNAR", decimal? CapacidadMaxima = null, [StringLength(10)] string? UnidadCapacidad = null);

public sealed record DatosEstadoUbicacion([Required] bool? Activo, [Required, StringLength(500)] string Motivo);
public sealed record DatosConfiguracionUbicacion([Required, StringLength(30)] string Zona,
    [Required, RegularExpression("AMBIENTE|REFRIGERADO|CONTROLADO|INFLAMABLE")] string Condicion,
    decimal? CapacidadMaxima, [StringLength(10)] string? UnidadCapacidad, [Required, StringLength(500)] string Motivo);

[ApiController]
[Authorize(Policy = "GestionarUbicaciones")]
[Route("api/ubicaciones")]
public sealed class UbicacionesController(ISender mediador) : ControllerBase
{
    [HttpPatch("{id:guid}/configuracion")]
    public async Task<IActionResult> Configurar(Guid id, DatosConfiguracionUbicacion datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario) || usuario==Guid.Empty) return Unauthorized();
        if(id==Guid.Empty || string.IsNullOrWhiteSpace(datos.Zona) || string.IsNullOrWhiteSpace(datos.Motivo) || !CapacidadValida(datos.CapacidadMaxima,datos.UnidadCapacidad))
            return BadRequest(new { mensaje="Indica zona, perfil, capacidad con unidad base y motivo validos." });
        var existe = await mediador.Send(new ConfigurarUbicacion(id,datos.Zona.Trim(),datos.Condicion,datos.CapacidadMaxima,datos.UnidadCapacidad,datos.Motivo.Trim(),usuario),ct);
        return existe ? Ok(new { id }) : NotFound();
    }

    [HttpGet("alternativas")]
    public async Task<ActionResult<IReadOnlyList<Ubicacion>>> Alternativas([FromQuery] Guid articuloId,[FromQuery] decimal cantidad,
        [FromQuery] string almacen="CENTRAL",[FromQuery] Guid? excluirId=null,CancellationToken ct=default)
    {
        if(articuloId==Guid.Empty || cantidad<=0 || cantidad>9999999999.99m || decimal.Round(cantidad,2)!=cantidad || almacen is not ("CENTRAL" or "SUBALMACEN")) return BadRequest();
        return Ok(await mediador.Send(new ConsultarAlternativasUbicacion(articuloId,cantidad,almacen,excluirId),ct));
    }

    [HttpPatch("{id:guid}/estado")]
    public async Task<IActionResult> CambiarEstado(Guid id, DatosEstadoUbicacion datos, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario)
            || usuario == Guid.Empty) return Unauthorized();
        if (id == Guid.Empty || datos.Activo is null || string.IsNullOrWhiteSpace(datos.Motivo))
            return BadRequest(new { mensaje = "Indica ubicacion, estado y motivo." });
        var resultado = await mediador.Send(new CambiarEstadoUbicacion(id, datos.Activo.Value, datos.Motivo.Trim(), usuario), ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }

    [HttpPost]
    public async Task<IActionResult> Registrar(DatosUbicacion datos, CancellationToken cancelacion)
    {
        if(string.IsNullOrWhiteSpace(datos.Clave) || string.IsNullOrWhiteSpace(datos.Zona) || !CapacidadValida(datos.CapacidadMaxima,datos.UnidadCapacidad)) return BadRequest();
        try
        {
            var id = await mediador.Send(new RegistrarUbicacion(datos.Almacen, datos.AreaId, datos.Clave, datos.Descripcion, datos.Condicion,datos.Zona.Trim(),datos.CapacidadMaxima,datos.UnidadCapacidad), cancelacion);
            return id is null ? Conflict(new { mensaje = "La clave ya existe." }) : StatusCode(201, new { id });
        }
        catch(PostgresException ex) when(ex.SqlState=="23503")
        {
            return BadRequest(new { mensaje="La unidad de capacidad no existe en el catalogo." });
        }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Ubicacion>>> Consultar([FromQuery] string? almacen, CancellationToken cancelacion)
        => Ok(await mediador.Send(new ConsultarUbicaciones(almacen), cancelacion));

    private static bool CapacidadValida(decimal? capacidad,string? unidad)
        => capacidad is null ? unidad is null : capacidad>0 && capacidad<=9999999999.99m && decimal.Round(capacidad.Value,2)==capacidad && !string.IsNullOrWhiteSpace(unidad);
}
