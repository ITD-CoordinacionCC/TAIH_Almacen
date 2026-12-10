using Npgsql;
using System.Text.Json;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaCapacidad(NpgsqlDataSource replica) : ILecturaCapacidad
{
    public async Task<JsonElement> Estimar(EstimarCapacidad consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("SELECT almacen.estimar_capacidad(@tipo,@desde,@hasta)");
        cmd.Parameters.AddWithValue("tipo",consulta.Tipo);
        cmd.Parameters.AddWithValue("desde",consulta.Desde);
        cmd.Parameters.AddWithValue("hasta",consulta.Hasta);
        return JsonSerializer.Deserialize<JsonElement>((string)(await cmd.ExecuteScalarAsync(cancellationToken))!);
    }
}
