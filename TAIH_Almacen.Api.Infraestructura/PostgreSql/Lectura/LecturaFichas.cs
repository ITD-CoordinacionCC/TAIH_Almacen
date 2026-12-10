using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaFichas(NpgsqlDataSource replica) : ILecturaFichas
{
    public async Task<JsonElement?> Consultar(ConsultarFicha consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand();
        if (consulta.Id is Guid id)
        {
            cmd.CommandText = "SELECT to_jsonb(f) FROM almacen.detalle_ficha_consumo f WHERE id=@id";
            cmd.Parameters.AddWithValue("id",id);
        }
        else
        {
            cmd.CommandText = """
                SELECT to_jsonb(f) FROM almacen.detalle_ficha_consumo f WHERE tipo_atencion_id=@tipo
                    AND aprobada_en IS NOT NULL AND vigente_desde<=@fecha ORDER BY vigente_desde DESC LIMIT 1
                """;
            cmd.Parameters.AddWithValue("tipo",consulta.Tipo!.Value);
            cmd.Parameters.AddWithValue("fecha",consulta.Fecha!.Value);
        }
        return await cmd.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
