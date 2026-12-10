using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Contingencia;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaContingencia(NpgsqlDataSource replica) : ILecturaContingencia
{
    public async Task<IReadOnlyList<JsonElement>> Consultar(ConsultarContingencias consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT to_jsonb(c) FROM almacen.seguimiento_contingencia c
            WHERE (@folio IS NULL OR folio=@folio) AND (NOT @incidencias OR jsonb_array_length(incidencias)>0)
            ORDER BY capturada_en DESC NULLS LAST,id LIMIT 100 OFFSET @desplazamiento
            """);
        cmd.Parameters.AddWithValue("folio",NpgsqlDbType.Text,(object?)consulta.Folio ?? DBNull.Value);
        cmd.Parameters.AddWithValue("incidencias",consulta.ConIncidencias);
        cmd.Parameters.AddWithValue("desplazamiento",consulta.Desplazamiento);
        await using var filas = await cmd.ExecuteReaderAsync(cancellationToken);
        var resultado = new List<JsonElement>();
        while (await filas.ReadAsync(cancellationToken))
            resultado.Add(JsonSerializer.Deserialize<JsonElement>(filas.GetString(0)));
        return resultado;
    }
}
