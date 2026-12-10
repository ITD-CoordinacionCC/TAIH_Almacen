using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class OrigenesRecepcion(NpgsqlDataSource principal,NpgsqlDataSource replica) : IOrigenesRecepcion
{
    public async Task<Guid> Registrar(CapturarRecepcionOrigen solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.registrar_recepcion_origen(@id,@datos,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<Guid> Revisar(RevisarRecepcionOrigen solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.revisar_origen_recepcion(@id,@datos,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.RecepcionId);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid id,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('origen',to_jsonb(o)-'solicitud','folio',r.folio,
              'confirmada',EXISTS(SELECT FROM almacen.recepcion_confirmacion c WHERE c.recepcion_id=r.id),
              'partidas',(SELECT coalesce(jsonb_agg(to_jsonb(d) ORDER BY d.id),'[]') FROM almacen.recepcion_detalle d WHERE d.recepcion_id=r.id))::text
            FROM almacen.origen_recepcion o JOIN almacen.recepcion r ON r.id=o.recepcion_id WHERE r.id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
