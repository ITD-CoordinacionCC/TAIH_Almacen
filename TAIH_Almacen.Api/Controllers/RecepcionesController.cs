using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Controllers;

public sealed record DatosPartidaRecepcion(Guid ArticuloId, string? Lote, DateOnly? Caducidad, decimal Recibida,
    string Condicion, Guid? UbicacionDestinoId, string? Observaciones, bool RequiereAceptacionTecnica);
public sealed record DatosRecepcion(string Folio, Guid ProveedorId, string Documento, string? Orden, Guid? EntregaId,
    IReadOnlyList<DatosPartidaRecepcion> Partidas);
public sealed record DatosTraslado(string FolioRecepcion, IReadOnlyList<PartidaTraslado> Partidas);
public sealed record DatosDictamen(string Resultado, string? Observacion, string? Evidencia);
public sealed record DatosValidacionRecepcion(IReadOnlyList<ValidacionPartida> Partidas);
public sealed record DatosConfirmacionRecepcion(Guid OperacionId);

[ApiController]
[Authorize(Policy = "GestionarRecepcion")]
[Route("api/recepciones")]
public sealed class RecepcionesController(ISender mediador) : ControllerBase
{

    [HttpGet("catalogo/{tipo}")]
    public async Task<IActionResult> BuscarCatalogo(string tipo, [FromQuery] string? q,
        [FromServices] NpgsqlDataSource lectura, CancellationToken cancellationToken)
    {
        var consulta = tipo switch
        {
            "proveedores" => "SELECT id, razon_social, rfc FROM almacen.proveedor WHERE activo",
            "articulos" => "SELECT id, nombre, clave FROM almacen.articulo WHERE activo",
            "ubicaciones" => "SELECT id, concat_ws(' · ', clave, almacen, descripcion), clave FROM almacen.ubicacion WHERE activo",
            _ => null
        };
        if (consulta is null) return NotFound();

        q = q?.Trim() ?? "";
        if (q.Length > 100) return BadRequest("Usa hasta 100 caracteres para buscar.");

        await using var comando = lectura.CreateCommand($"""
            SELECT id, nombre, clave
            FROM ({consulta}) AS catalogo(id, nombre, clave)
            WHERE strpos(lower(nombre), lower(@q)) > 0
               OR strpos(lower(clave), lower(@q)) > 0
               OR @q = ''
            ORDER BY nombre, id
            LIMIT 31
            """);
        comando.Parameters.AddWithValue("q", q);

        var opciones = new List<object>();
        await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
        while (await lector.ReadAsync(cancellationToken))
            opciones.Add(new
            {
                id = lector.GetGuid(0),
                nombre = lector.GetString(1),
                clave = lector.IsDBNull(2) ? null : lector.GetString(2)
            });

        return Ok(new { opciones = opciones.Take(30), hayMas = opciones.Count > 30 });
    }

    [HttpPost("transferencias/{transferenciaId:guid}")]
    public async Task<IActionResult> ImportarTransferencia(Guid transferenciaId, DatosTraslado datos, CancellationToken cancelacion)
    {
        if (!TryUsuario(out var usuario)) return Forbid();
        if (transferenciaId == Guid.Empty || string.IsNullOrWhiteSpace(datos.FolioRecepcion) || datos.FolioRecepcion.Length > 20 ||
            datos.Partidas is null || datos.Partidas.Count == 0 || datos.Partidas.Any(p => p is null ||
                p.DetalleId == Guid.Empty || p.UbicacionId == Guid.Empty || p.Recibida < 0 || p.Recibida > 9999999999.99m ||
                decimal.Round(p.Recibida, 2) != p.Recibida ||
                p.Condicion is not ("CORRECTA" or "DANADA" or "CADUCIDAD_CORTA" or "NO_CONFORME" or "DOCUMENTACION_INCOMPLETA")) ||
            datos.Partidas.Select(p => p.DetalleId).Distinct().Count() != datos.Partidas.Count)
            return BadRequest("Folio o partidas de traslado invalidos.");
        try
        {
            var id = await mediador.Send(new ImportarTransferencia(transferenciaId, datos.FolioRecepcion, usuario, datos.Partidas), cancelacion);
            return Ok(new { recepcionId = id });
        }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }

    [HttpGet("{id:guid}/comprobante")]
    public async Task<ActionResult<ComprobanteRecepcion>> ConsultarComprobante(Guid id, CancellationToken cancelacion)
    {
        if (!TryUsuario(out _)) return Forbid();
        var comprobante = await mediador.Send(new ConsultarComprobanteRecepcion(id), cancelacion);
        return comprobante is null ? NotFound() : Ok(comprobante);
    }

    [HttpGet("{id:guid}/validacion")]
    public async Task<ActionResult<ValidacionRecepcion>> Consultar(Guid id, CancellationToken cancelacion)
    {
        if (!TryUsuario(out _)) return Forbid();
        var resultado = await mediador.Send(new ConsultarValidacionRecepcion(id), cancelacion);
        return resultado is null ? NotFound() : Ok(resultado);
    }

    [HttpPost]
    public async Task<IActionResult> Registrar(DatosRecepcion datos, CancellationToken cancelacion)
    {
        if (!TryUsuario(out var usuario)) return Forbid();
        if (string.IsNullOrWhiteSpace(datos.Folio) || datos.Folio.Length > 20 || datos.ProveedorId == Guid.Empty ||
            string.IsNullOrWhiteSpace(datos.Documento) || datos.Documento.Length > 60 || datos.Orden?.Length > 60 ||
            datos.Partidas is null || datos.Partidas.Count == 0 || datos.Partidas.Any(p => p is null || p.ArticuloId == Guid.Empty ||
                p.Recibida < 0 || p.Recibida > 9999999999.99m || decimal.Round(p.Recibida,2) != p.Recibida ||
                p.Lote?.Length > 40 || p.Observaciones?.Length > 300 ||
                p.Condicion is not ("CORRECTA" or "DANADA" or "CADUCIDAD_CORTA" or "NO_CONFORME" or "DOCUMENTACION_INCOMPLETA")))
            return BadRequest("Datos de recepcion invalidos.");
        var partidas = datos.Partidas.Select(p => new PartidaRecepcion(Guid.Empty, p.ArticuloId, p.Lote, p.Caducidad, p.Recibida,
            p.Condicion, p.UbicacionDestinoId, p.Observaciones, p.RequiereAceptacionTecnica)).ToArray();
        var comando = new RegistrarRecepcion(Guid.Empty, datos.Folio, datos.ProveedorId, datos.Documento, datos.Orden, datos.EntregaId, usuario, partidas);
        try { return StatusCode(201, await mediador.Send(new RegistrarRecepcionAutomatica(comando), cancelacion)); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }
    [HttpPost("{id:guid}/partidas/{detalle:guid}/dictamen")]
    public async Task<IActionResult> Dictaminar(Guid id, Guid detalle, DatosDictamen datos, CancellationToken cancelacion)
    {
        if (!TryUsuario(out var usuario)) return Forbid();
        if (id == Guid.Empty || detalle == Guid.Empty || datos.Resultado is not ("PENDIENTE" or "ACEPTADA" or "RECHAZADA"))
            return BadRequest("Datos de dictamen invalidos.");
        try { await mediador.Send(new RegistrarDictamen(id, detalle, usuario, datos.Resultado, datos.Observacion, datos.Evidencia), cancelacion); return NoContent(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }

    [HttpPost("{id:guid}/validacion")]
    public async Task<IActionResult> Validar(Guid id, DatosValidacionRecepcion datos, CancellationToken cancelacion)
    {
        if (!TryUsuario(out var usuario)) return Forbid();
        if (id == Guid.Empty || datos.Partidas is null || datos.Partidas.Count == 0 ||
            datos.Partidas.Any(p => p is null || p.DetalleId == Guid.Empty || p.Aceptada < 0 || p.Rechazada < 0 || p.Retenida < 0 ||
                decimal.Round(p.Aceptada, 2) != p.Aceptada || decimal.Round(p.Rechazada, 2) != p.Rechazada || decimal.Round(p.Retenida, 2) != p.Retenida))
            return BadRequest("Datos de validacion invalidos.");
        try { await mediador.Send(new ValidarRecepcion(id, usuario, datos.Partidas), cancelacion); return NoContent(); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }
    [HttpPost("{id:guid}/confirmacion")]
    public async Task<IActionResult> Confirmar(Guid id, DatosConfirmacionRecepcion datos, CancellationToken cancelacion)
    {
        if (!TryUsuario(out var usuario)) return Forbid();
        if (id == Guid.Empty || datos.OperacionId == Guid.Empty) return BadRequest("Datos de confirmacion invalidos.");
        try { var confirmado = await mediador.Send(new ConfirmarRecepcion(id, datos.OperacionId, usuario), cancelacion); return Ok(new { recepcionId = confirmado }); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { return Conflict(new { mensaje = ex.MessageText }); }
    }
    private bool TryUsuario(out Guid usuario)
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out usuario) && usuario != Guid.Empty;
}
