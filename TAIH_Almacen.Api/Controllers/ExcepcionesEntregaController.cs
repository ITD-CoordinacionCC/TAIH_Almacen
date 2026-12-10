using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosExcepcionEntrega(Guid Id,[Required,StringLength(60)] string Referencia,
    [Required,RegularExpression("REFERENCIA_INEXISTENTE|REFERENCIA_DUPLICADA|ORIGEN_NO_ACLARADO")] string Tipo,
    [Required,StringLength(2000)] string Motivo,JsonElement Datos);
public sealed record AclaracionEntrega([Required,StringLength(60)] string ReferenciaCorrecta,
    [Required,StringLength(2000)] string Motivo,[Required,StringLength(2000)] string Evidencia);

[ApiController]
[Route("api/entregas-previstas")]
[Authorize(Policy="GestionarRecepcion")]
public sealed class ExcepcionesEntregaController(ISender mediador) : ControllerBase
{
    [HttpPost("excepciones")]
    public async Task<IActionResult> Registrar(DatosExcepcionEntrega datos,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(datos.Id==Guid.Empty || datos.Datos.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return BadRequest("Indique identificador y datos de la referencia en excepcion.");
        try
        {
            return Ok(new { excepcionId=await mediador.Send(new RegistrarExcepcionEntrega(datos.Id,datos.Referencia,datos.Tipo,datos.Motivo,datos.Datos,usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpPost("excepciones/{id:guid}/aclaracion")]
    public async Task<IActionResult> Aclarar(Guid id,AclaracionEntrega datos,CancellationToken ct)
    {
        if(!TryUsuario(out var usuario)) return Forbid();
        if(id==Guid.Empty) return BadRequest("Indique la excepcion.");
        try
        {
            return Ok(new { excepcionId=await mediador.Send(new AclararExcepcionEntrega(id,JsonSerializer.SerializeToElement(datos,JsonSerializerOptions.Web),usuario),ct) });
        }
        catch(PostgresException ex) when(ex.SqlState=="P0001") { return Conflict(new { mensaje=ex.MessageText }); }
    }
    [HttpGet("{referencia}/seguimiento")]
    public async Task<IActionResult> Consultar(string referencia,CancellationToken ct)
    {
        var resultado=await mediador.Send(new ConsultarSeguimientoEntrega(referencia),ct);
        return resultado is null ? NotFound() : Ok(resultado);
    }
    private bool TryUsuario(out Guid usuario)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"),out usuario) && usuario!=Guid.Empty;
}
