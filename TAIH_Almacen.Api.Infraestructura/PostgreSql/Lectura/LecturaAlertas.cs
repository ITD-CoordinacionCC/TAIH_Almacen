using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaAlertas(NpgsqlDataSource replica) : ILecturaAlertas
{
    public async Task<IReadOnlyList<JsonElement>> Consultar(ConsultarAlertas consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT to_jsonb(a) FROM almacen.seguimiento_alerta a WHERE (@id IS NULL OR id=@id)
                AND (@todas OR (resuelta_en IS NULL AND sustituida_en IS NULL)) ORDER BY creada_en DESC,id
            """);
        cmd.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)consulta.Id ?? DBNull.Value);
        cmd.Parameters.AddWithValue("todas", consulta.IncluirResueltas);
        await using var filas = await cmd.ExecuteReaderAsync(cancellationToken);
        var resultado = new List<JsonElement>();
        while (await filas.ReadAsync(cancellationToken))
            resultado.Add(JsonSerializer.Deserialize<JsonElement>(filas.GetString(0)));
        return resultado;
    }
}
