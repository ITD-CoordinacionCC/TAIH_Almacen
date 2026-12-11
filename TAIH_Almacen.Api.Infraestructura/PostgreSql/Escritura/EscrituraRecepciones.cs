using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraRecepciones(NpgsqlDataSource principal) : IEscrituraRecepciones
{
    public async Task<RecepcionRegistrada> RegistrarAutomaticamente(RegistrarRecepcion comando, CancellationToken cancelacion)
    {
        await using var conexion = await principal.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);
        // Los UUID se generan en PostgreSQL y se conservan en el orden de captura.
        await using var generar = new NpgsqlCommand(
            "SELECT gen_random_uuid() FROM generate_series(0,@cantidad)", conexion, transaccion);
        generar.Parameters.AddWithValue("cantidad", comando.Partidas.Count);
        var ids = new List<Guid>();
        await using (var lector = await generar.ExecuteReaderAsync(cancelacion))
            while (await lector.ReadAsync(cancelacion)) ids.Add(lector.GetGuid(0));
        var partidas = comando.Partidas.Select((p,i) => p with { Id = ids[i+1] }).ToArray();
        await using var sql = new NpgsqlCommand(
            "SELECT almacen.registrar_recepcion(@id,@folio,@proveedor,@documento,@orden,@entrega,@usuario,@partidas)",
            conexion, transaccion);
        sql.Parameters.AddWithValue("id", ids[0]);
        sql.Parameters.AddWithValue("folio", comando.Folio);
        sql.Parameters.AddWithValue("proveedor", comando.ProveedorId);
        sql.Parameters.AddWithValue("documento", comando.Documento);
        sql.Parameters.AddWithValue("orden", NpgsqlDbType.Text, (object?)comando.Orden ?? DBNull.Value);
        sql.Parameters.AddWithValue("entrega", NpgsqlDbType.Uuid, (object?)comando.EntregaId ?? DBNull.Value);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        sql.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(partidas, JsonSerializerOptions.Web));
        var id = (Guid)(await sql.ExecuteScalarAsync(cancelacion))!;
        await transaccion.CommitAsync(cancelacion);
        return new(id,partidas.Select(p=>p.Id).ToArray());
    }
    public async Task<Guid> Importar(ImportarTransferencia comando, CancellationToken cancelacion)
    {
        await using var sql = principal.CreateCommand("SELECT almacen.importar_transferencia(@id,@folio,@usuario,@partidas)");
        sql.Parameters.AddWithValue("id", comando.TransferenciaId);
        sql.Parameters.AddWithValue("folio", comando.FolioRecepcion);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        var partidas = comando.Partidas.OrderBy(p => p.DetalleId);
        sql.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(partidas, JsonSerializerOptions.Web));
        return (Guid)(await sql.ExecuteScalarAsync(cancelacion))!;
    }

    public async Task<Guid> Registrar(RegistrarRecepcion comando, CancellationToken cancelacion)
    {
        await using var sql = principal.CreateCommand("SELECT almacen.registrar_recepcion(@id,@folio,@proveedor,@documento,@orden,@entrega,@usuario,@partidas)");
        sql.Parameters.AddWithValue("id", comando.Id);
        sql.Parameters.AddWithValue("folio", comando.Folio);
        sql.Parameters.AddWithValue("proveedor", comando.ProveedorId);
        sql.Parameters.AddWithValue("documento", comando.Documento);
        sql.Parameters.AddWithValue("orden", NpgsqlDbType.Text, (object?)comando.Orden ?? DBNull.Value);
        sql.Parameters.AddWithValue("entrega", NpgsqlDbType.Uuid, (object?)comando.EntregaId ?? DBNull.Value);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        sql.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(comando.Partidas, JsonSerializerOptions.Web));
        return (Guid)(await sql.ExecuteScalarAsync(cancelacion))!;
    }
    public async Task Dictaminar(RegistrarDictamen comando, CancellationToken cancelacion)
    {
        await using var sql = principal.CreateCommand("SELECT almacen.registrar_dictamen(@recepcion,@detalle,@usuario,@resultado,@observacion,@evidencia)");
        sql.Parameters.AddWithValue("recepcion", comando.RecepcionId);
        sql.Parameters.AddWithValue("detalle", comando.DetalleId);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        sql.Parameters.AddWithValue("resultado", comando.Resultado);
        sql.Parameters.AddWithValue("observacion", NpgsqlDbType.Text, (object?)comando.Observacion ?? DBNull.Value);
        sql.Parameters.AddWithValue("evidencia", NpgsqlDbType.Text, (object?)comando.Evidencia ?? DBNull.Value);
        await sql.ExecuteNonQueryAsync(cancelacion);
    }
    public async Task Validar(ValidarRecepcion comando, CancellationToken cancelacion)
    {
        await using var sql = principal.CreateCommand("SELECT almacen.validar_recepcion(@recepcion, @usuario, @partidas)");
        sql.Parameters.AddWithValue("recepcion", comando.RecepcionId);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        sql.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(comando.Partidas, JsonSerializerOptions.Web));
        await sql.ExecuteNonQueryAsync(cancelacion);
    }
    public async Task<Guid> Confirmar(ConfirmarRecepcion comando, CancellationToken cancelacion)
    {
        await using var sql = principal.CreateCommand("SELECT almacen.confirmar_recepcion(@recepcion, @operacion, @usuario)");
        sql.Parameters.AddWithValue("recepcion", comando.RecepcionId);
        sql.Parameters.AddWithValue("operacion", comando.OperacionId);
        sql.Parameters.AddWithValue("usuario", comando.UsuarioId);
        return (Guid)(await sql.ExecuteScalarAsync(cancelacion))!;
    }
}
