using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaSeguimientoReabasto(NpgsqlDataSource replica) : ILecturaSeguimientoReabasto
{
    public async Task<JsonElement?> Materiales(string folio, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("SELECT to_jsonb(s)::text FROM almacen.seguimiento_materiales s WHERE folio=@folio");
        cmd.Parameters.AddWithValue("folio", folio);
        return await cmd.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }

    public async Task<SeguimientoReabasto?> Consultar(string folio, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT folio, propuesta_id, canal, limite_respuesta, respaldo, solicitada, confirmada, recibida,
                pendiente, estado, entradas, generada_por, generada_en, historial
            FROM almacen.seguimiento_reabasto WHERE folio=@folio
            """);
        cmd.Parameters.AddWithValue("folio", folio);
        await using var fila = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await fila.ReadAsync(cancellationToken)) return null;
        return new(fila.GetString(0), fila.GetGuid(1), fila.GetString(2), fila.GetFieldValue<DateTimeOffset>(3),
            JsonSerializer.Deserialize<JsonElement>(fila.GetString(4)), fila.GetDecimal(5), fila.GetDecimal(6),
            fila.GetDecimal(7), fila.GetDecimal(8), fila.GetString(9), JsonSerializer.Deserialize<JsonElement>(fila.GetString(10)),
            fila.GetGuid(11), fila.GetFieldValue<DateTimeOffset>(12), JsonSerializer.Deserialize<JsonElement>(fila.GetString(13)));
    }
}
