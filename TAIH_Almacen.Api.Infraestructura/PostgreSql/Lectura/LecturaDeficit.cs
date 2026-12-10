using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaDeficit(NpgsqlDataSource replica) : ILecturaDeficit
{
    public async Task<JsonElement?> Consultar(Guid id,CancellationToken cancellationToken)
    {
        await using var cmd=replica.CreateCommand("SELECT to_jsonb(e) FROM almacen.seguimiento_deficit e WHERE id=@id");
        cmd.Parameters.AddWithValue("id",id);
        return await cmd.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
