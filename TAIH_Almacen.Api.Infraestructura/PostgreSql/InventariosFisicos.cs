using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class InventariosFisicos(NpgsqlDataSource principal,NpgsqlDataSource replica) : IInventariosFisicos
{
    public async Task<Guid> Planificar(PlanificarInventarioFisico solicitud,CancellationToken ct)
    {
        var plan=solicitud.Plan;
        await using var cmd=principal.CreateCommand("SELECT almacen.planificar_inventario(@id,@folio,@tipo,@fecha,@responsable,@zonas,@articulos,@contadores,@actor)");
        cmd.Parameters.AddWithValue("id",plan.Id);
        cmd.Parameters.AddWithValue("folio",plan.Folio);
        cmd.Parameters.AddWithValue("tipo",plan.Tipo);
        cmd.Parameters.AddWithValue("fecha",plan.ProgramadoPara);
        cmd.Parameters.AddWithValue("responsable",plan.ResponsableId);
        cmd.Parameters.AddWithValue("zonas",plan.Ubicaciones.ToArray());
        cmd.Parameters.AddWithValue("articulos",plan.Articulos.ToArray());
        cmd.Parameters.AddWithValue("contadores",plan.Contadores.ToArray());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<Guid> Abrir(AbrirInventarioFisico solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.abrir_inventario(@id,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid id,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('inventario',to_jsonb(c),'plan',to_jsonb(p)-'solicitud',
                'foto',(SELECT coalesce(jsonb_agg(to_jsonb(d) ORDER BY d.id),'[]') FROM almacen.conteo_detalle d WHERE d.conteo_id=c.id),
                'movimientosPosteriores',(SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m.id),'[]')
                   FROM almacen.movimiento m WHERE p.corte_en IS NOT NULL AND m.id>p.movimiento_corte
                      AND m.ubicacion_id=ANY(p.ubicaciones)
                      AND (cardinality(p.articulos)=0 OR m.articulo_id=ANY(p.articulos))))::text
            FROM almacen.conteo_fisico c LEFT JOIN almacen.plan_inventario_fisico p ON p.conteo_id=c.id WHERE c.id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
