using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraDeficit(NpgsqlDataSource principal) : IEscrituraDeficit
{
    public async Task<Guid> Evaluar(EvaluarDeficit comando,CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.evaluar_deficit(@op,@tipo,@desde,@hasta,@turno,@actor)");
        cmd.Parameters.AddWithValue("op",comando.Operacion);
        cmd.Parameters.AddWithValue("tipo",comando.Tipo);
        cmd.Parameters.AddWithValue("desde",comando.Desde);
        cmd.Parameters.AddWithValue("hasta",comando.Hasta);
        cmd.Parameters.AddWithValue("turno",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(comando.Turno,JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("actor",comando.Actor);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
