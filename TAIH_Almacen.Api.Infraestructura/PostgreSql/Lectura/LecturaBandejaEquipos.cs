using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaBandejaEquipos(NpgsqlDataSource principal) : ILecturaBandejaEquipos
{
    public async Task<BandejaEquipos> Listar(ListarPrestamos q,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("""
            WITH resumen AS (
              SELECT s.*,coalesce(a.nombre,'Trabajo Social') AS area,
                coalesce(p.solicitadas,0)-coalesce(e.entregadas,0) AS pendiente_entrega,
                coalesce(e.entregadas,0)-coalesce(e.devueltas,0) AS pendiente_devolucion,
                coalesce(e.vencido,false) AS vencido,
                CASE WHEN s.estado='AUTORIZADO' AND coalesce(e.entregadas,0)>0 THEN
                  CASE WHEN e.devueltas=e.entregadas AND p.solicitadas=e.entregadas THEN 'DEVUELTO'
                       WHEN e.devueltas>0 THEN 'DEVUELTO_PARCIAL'
                       WHEN p.solicitadas>e.entregadas THEN 'ENTREGADO_PARCIAL'
                       ELSE 'ENTREGADO' END
                  ELSE s.estado END AS estado_actual
              FROM almacen.solicitud_equipo s LEFT JOIN almacen.area_ref a ON a.area_id=s.area_id
              LEFT JOIN LATERAL(SELECT sum(solicitada)::integer AS solicitadas
                FROM almacen.solicitud_equipo_partida WHERE solicitud_id=s.id) p ON true
              LEFT JOIN LATERAL(SELECT count(*)::integer AS entregadas,
                  count(*) FILTER(WHERE devuelto_en IS NOT NULL)::integer AS devueltas,
                  bool_or(devuelto_en IS NULL AND fecha_prevista_devolucion<now()) AS vencido
                FROM almacen.asignacion_equipo WHERE solicitud_equipo_id=s.id) e ON true
              WHERE (@area IS NULL OR s.area_id=@area)
                AND (@q='' OR strpos(lower(s.folio),lower(@q))>0 OR strpos(lower(s.folio_referencia),lower(@q))>0
                     OR strpos(lower(coalesce(a.nombre,'Trabajo Social')),lower(@q))>0)
            )
            SELECT folio,folio_referencia,estado_actual,area,fecha_requerida,creada_en,
                pendiente_entrega,pendiente_devolucion,vencido
            FROM resumen WHERE @estado='TODAS' OR estado_actual=@estado
                OR (@estado='PENDIENTES' AND estado_actual NOT IN ('RECHAZADO','CANCELADO','DEVUELTO'))
                OR (@estado='EN_PRESTAMO' AND pendiente_devolucion>0)
                OR (@estado='VENCIDOS' AND vencido)
            ORDER BY vencido DESC,fecha_requerida,creada_en,id LIMIT @limite OFFSET @desde
            """);
        cmd.Parameters.AddWithValue("area",NpgsqlDbType.Uuid,(object?)q.AreaAutorizada??DBNull.Value);
        cmd.Parameters.AddWithValue("q",q.Busqueda??"");cmd.Parameters.AddWithValue("estado",q.Estado);
        cmd.Parameters.AddWithValue("limite",q.Tamano+1);cmd.Parameters.AddWithValue("desde",(q.Pagina-1)*q.Tamano);
        var filas=new List<ResumenPrestamo>();
        await using var r=await cmd.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))filas.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.GetFieldValue<DateTimeOffset>(4),r.GetFieldValue<DateTimeOffset>(5),r.GetInt32(6),r.GetInt32(7),r.GetBoolean(8)));
        return new(filas.Take(q.Tamano).ToArray(),q.Pagina,filas.Count>q.Tamano);
    }

    public async Task<IReadOnlyList<UbicacionRetorno>> Ubicaciones(CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("""
            SELECT id,clave,descripcion,condicion FROM almacen.ubicacion
            WHERE activo AND almacen='CENTRAL' ORDER BY clave
            """);
        var filas=new List<UbicacionRetorno>();await using var r=await cmd.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))filas.Add(new(r.GetGuid(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.GetString(3)));
        return filas;
    }
}
