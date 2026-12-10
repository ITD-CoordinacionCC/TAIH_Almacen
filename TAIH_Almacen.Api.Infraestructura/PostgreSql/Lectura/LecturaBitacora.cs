using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaBitacora(NpgsqlDataSource replica) : ILecturaBitacora
{
    public async Task<IReadOnlyList<EventoBitacora>> Consultar(ConsultarBitacora consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT id,folio,folio_relacionado,entidad,entidad_id,accion,usuario_id,ocurrido_en,detalle,antecedente_id
            FROM almacen.bitacora WHERE (@folio IS NULL OR folio=@folio OR folio_relacionado=@folio)
                AND (@actor IS NULL OR usuario_id=@actor)
                AND (@desde IS NULL OR ocurrido_en>=@desde) AND (@hasta IS NULL OR ocurrido_en<@hasta)
            ORDER BY ocurrido_en NULLS LAST,id LIMIT @limite OFFSET @desplazamiento
            """);
        cmd.Parameters.AddWithValue("folio", NpgsqlDbType.Text, (object?)consulta.Folio ?? DBNull.Value);
        cmd.Parameters.AddWithValue("actor", NpgsqlDbType.Uuid, (object?)consulta.Actor ?? DBNull.Value);
        cmd.Parameters.AddWithValue("desde", NpgsqlDbType.TimestampTz, (object?)consulta.Desde?.UtcDateTime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("hasta", NpgsqlDbType.TimestampTz, (object?)consulta.Hasta?.UtcDateTime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("limite", consulta.Limite);
        cmd.Parameters.AddWithValue("desplazamiento", consulta.Desplazamiento);
        await using var fila = await cmd.ExecuteReaderAsync(cancellationToken);
        var eventos = new List<EventoBitacora>();
        while (await fila.ReadAsync(cancellationToken))
        {
            eventos.Add(new(fila.GetInt64(0), fila.IsDBNull(1) ? null : fila.GetString(1),
                fila.IsDBNull(2) ? null : fila.GetString(2), fila.GetString(3), fila.GetGuid(4), fila.GetString(5),
                fila.IsDBNull(6) ? null : fila.GetGuid(6), fila.IsDBNull(7) ? null : fila.GetFieldValue<DateTimeOffset>(7),
                fila.IsDBNull(8) ? null : JsonSerializer.Deserialize<JsonElement>(fila.GetString(8)),
                fila.IsDBNull(9) ? null : fila.GetInt64(9)));
        }
        return eventos;
    }
}
