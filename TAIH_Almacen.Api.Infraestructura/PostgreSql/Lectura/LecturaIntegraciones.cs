using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Integraciones;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaIntegraciones(NpgsqlDataSource replica) : ILecturaIntegraciones
{
    public async Task<IReadOnlyList<JsonElement>> Consultar(ConsultarIntegraciones consulta,CancellationToken cancellationToken)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT to_jsonb(e) FROM almacen.supervision_integracion e WHERE (@id IS NULL OR id=@id)
                AND (@folio IS NULL OR folio=@folio) AND (@estado IS NULL OR estado=@estado)
            ORDER BY ocurrido_en DESC,id LIMIT 100 OFFSET @desplazamiento
            """);
        cmd.Parameters.AddWithValue("id",NpgsqlDbType.Uuid,(object?)consulta.Id ?? DBNull.Value);
        cmd.Parameters.AddWithValue("folio",NpgsqlDbType.Text,(object?)consulta.Folio ?? DBNull.Value);
        cmd.Parameters.AddWithValue("estado",NpgsqlDbType.Text,(object?)consulta.Estado ?? DBNull.Value);
        cmd.Parameters.AddWithValue("desplazamiento",consulta.Desplazamiento);
        await using var filas=await cmd.ExecuteReaderAsync(cancellationToken);
        var eventos=new List<JsonElement>();
        while (await filas.ReadAsync(cancellationToken))
            eventos.Add(JsonSerializer.Deserialize<JsonElement>(filas.GetString(0)));
        return eventos;
    }
}
