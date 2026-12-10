using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class CierresInventario(NpgsqlDataSource principal,NpgsqlDataSource replica) : ICierresInventario
{
    public async Task<Guid> Cerrar(CerrarInventarioFisico solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.cerrar_inventario(@conteo,@operacion,@actor,@evidencia,@destinatario,@partidas)");
        cmd.Parameters.AddWithValue("conteo",solicitud.InventarioId);
        cmd.Parameters.AddWithValue("operacion",solicitud.Datos.OperacionId);
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        cmd.Parameters.AddWithValue("evidencia",solicitud.Datos.Evidencia);
        cmd.Parameters.AddWithValue("destinatario",solicitud.Datos.Destinatario);
        cmd.Parameters.AddWithValue("partidas",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(solicitud.Datos.Partidas,JsonSerializerOptions.Web));
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid inventarioId,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("SELECT acta::text FROM almacen.cierre_inventario_fisico WHERE conteo_id=@id");
        cmd.Parameters.AddWithValue("id",inventarioId);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
