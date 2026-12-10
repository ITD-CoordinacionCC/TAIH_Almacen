using Npgsql;
using System.Text.Json;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class Sustituciones(NpgsqlDataSource principal) : ISustituciones
{
    public async Task<JsonElement?> Surtir(SurtirSustitucion comando, CancellationToken ct)
    {
        await using var sql = principal.CreateCommand(
            "SELECT almacen.surtir_sustitucion(@propuesta,@operacion,@existencia,@operador)::text");
        sql.Parameters.AddWithValue("propuesta", comando.PropuestaId);
        sql.Parameters.AddWithValue("operacion", comando.OperacionId);
        sql.Parameters.AddWithValue("existencia", comando.ExistenciaId);
        sql.Parameters.AddWithValue("operador", comando.Operador);
        return await sql.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }

    public async Task<Guid> Proponer(ProponerSustitucion comando, CancellationToken ct)
    {
        await using var sql = principal.CreateCommand(
            "SELECT almacen.proponer_sustitucion(@partida,@equivalencia,@cantidad,@operador)");
        sql.Parameters.AddWithValue("partida", comando.PartidaId);
        sql.Parameters.AddWithValue("equivalencia", comando.EquivalenciaId);
        sql.Parameters.AddWithValue("cantidad", (decimal)comando.Presentaciones);
        sql.Parameters.AddWithValue("operador", comando.Operador);
        return (Guid)(await sql.ExecuteScalarAsync(ct))!;
    }

    public async Task<string?> Decidir(DecidirSustitucion comando, CancellationToken ct)
    {
        await using var sql = principal.CreateCommand(
            "SELECT almacen.decidir_sustitucion(@propuesta,@operador,@etapa,@aceptada,@evidencia,@motivo)");
        sql.Parameters.AddWithValue("propuesta", comando.PropuestaId);
        sql.Parameters.AddWithValue("operador", comando.Operador);
        sql.Parameters.AddWithValue("etapa", comando.Etapa);
        sql.Parameters.AddWithValue("aceptada", comando.Aceptada);
        sql.Parameters.AddWithValue("evidencia", comando.Evidencia);
        sql.Parameters.AddWithValue("motivo", NpgsqlDbType.Text, (object?)comando.Motivo ?? DBNull.Value);
        return await sql.ExecuteScalarAsync(ct) as string;
    }
}