using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class CapturasFisicas(NpgsqlDataSource principal,NpgsqlDataSource replica) : ICapturasFisicas
{
    public async Task<Guid> Registrar(CapturarInventarioFisico solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.capturar_inventario(@conteo,@id,@datos,@actor)");
        cmd.Parameters.AddWithValue("conteo",solicitud.InventarioId);
        cmd.Parameters.AddWithValue("id",solicitud.Datos.Id);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(solicitud.Datos,JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid inventarioId,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('inventarioId',p.conteo_id,
              'capturas',(SELECT coalesce(jsonb_agg(to_jsonb(c)-'solicitud' || jsonb_build_object('resueltaPor',(
                 SELECT r.id FROM almacen.captura_inventario_fisico r WHERE r.resuelve_id=c.id)) ORDER BY c.registrado_en,c.id),'[]')
                 FROM almacen.captura_inventario_fisico c WHERE c.conteo_id=p.conteo_id),
              'zonas',(SELECT jsonb_agg(jsonb_build_object('ubicacionId',z,'pendiente',
                CASE WHEN EXISTS(SELECT FROM almacen.captura_inventario_fisico c WHERE c.conteo_id=p.conteo_id AND c.ubicacion_id=z
                      AND c.estado='PENDIENTE' AND NOT EXISTS(SELECT FROM almacen.captura_inventario_fisico r WHERE r.resuelve_id=c.id)) THEN true
                 WHEN EXISTS(SELECT FROM almacen.captura_inventario_fisico c WHERE c.conteo_id=p.conteo_id AND c.ubicacion_id=z AND c.tipo='ZONA_VACIA' AND c.estado='CAPTURADO') THEN false
                 WHEN NOT EXISTS(SELECT FROM almacen.captura_inventario_fisico c WHERE c.conteo_id=p.conteo_id AND c.ubicacion_id=z AND c.estado='CAPTURADO') THEN true
                 WHEN EXISTS(SELECT FROM almacen.conteo_detalle d WHERE d.conteo_id=p.conteo_id AND d.ubicacion_id=z AND d.cantidad_contada IS NULL) THEN true
                 WHEN EXISTS(SELECT FROM jsonb_array_elements(p.foto_equipos) e WHERE (e->>'ubicacion_id')::uuid=z
                     AND NOT EXISTS(SELECT FROM almacen.captura_inventario_fisico c WHERE c.conteo_id=p.conteo_id AND c.ubicacion_id=z
                        AND c.equipo_id=(e->>'id')::uuid AND c.estado='CAPTURADO')) THEN true
                 ELSE false END) ORDER BY z) FROM unnest(p.ubicaciones) z))::text
            FROM almacen.plan_inventario_fisico p WHERE p.conteo_id=@id
            """);
        cmd.Parameters.AddWithValue("id",inventarioId);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
