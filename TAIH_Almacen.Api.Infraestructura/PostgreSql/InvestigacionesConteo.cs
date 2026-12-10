using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class InvestigacionesConteo(NpgsqlDataSource principal,NpgsqlDataSource replica) : IInvestigacionesConteo
{
    public async Task<Guid> Ejecutar(GestionarInvestigacion solicitud,CancellationToken ct)
    {
        var accion=solicitud.Accion switch
        {
            AccionInvestigacion.Ordenar=>"ORDENAR",
            AccionInvestigacion.Recontar=>"RECONTAR",
            AccionInvestigacion.Resolver=>"RESOLVER",
            _=>throw new ArgumentOutOfRangeException(nameof(solicitud))
        };
        await using var cmd=principal.CreateCommand("SELECT almacen.gestionar_investigacion(@id,@accion,@datos,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("accion",accion);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid id,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('investigacion',to_jsonb(i)-'solicitud',
               'original',to_jsonb(o)-'solicitud','reconteo',to_jsonb(r)-'solicitud')::text
            FROM almacen.investigacion_conteo i JOIN almacen.captura_inventario_fisico o ON o.id=i.captura_id
            LEFT JOIN almacen.reconteo_fisico r ON r.investigacion_id=i.id WHERE i.id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
