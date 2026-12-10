using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraFichas(NpgsqlDataSource principal) : IEscrituraFichas
{
    public async Task<Guid> Guardar(GuardarFicha ficha, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.guardar_ficha(@id,@tipo,@unidad,@desde,@criticos,@consumos,@actor)");
        cmd.Parameters.AddWithValue("id",ficha.Id);
        cmd.Parameters.AddWithValue("tipo",ficha.Tipo);
        cmd.Parameters.AddWithValue("unidad",ficha.Unidad);
        cmd.Parameters.AddWithValue("desde",ficha.Desde);
        cmd.Parameters.AddWithValue("criticos",ficha.Criticos);
        cmd.Parameters.AddWithValue("consumos",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(ficha.Consumos,JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("actor",ficha.Actor);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<Guid> Aprobar(AprobarFicha ficha, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.aprobar_ficha(@id,@evidencia,@actor)");
        cmd.Parameters.AddWithValue("id",ficha.Id);
        cmd.Parameters.AddWithValue("evidencia",ficha.Evidencia);
        cmd.Parameters.AddWithValue("actor",ficha.Actor);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
