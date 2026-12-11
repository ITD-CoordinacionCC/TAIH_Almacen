using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaBandejaSolicitudes(NpgsqlDataSource replica) : ILecturaBandejaSolicitudes
{
    public async Task<BandejaSolicitudes> Consultar(ListarSolicitudes q,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT s.id,s.folio,s.estado,s.prioridad,coalesce(a.nombre,s.modulo_origen),s.modulo_origen,
                s.solicitado_en,s.requerida_para,
                (SELECT count(*)::integer FROM almacen.requisicion_detalle d WHERE d.requisicion_id=s.id)
            FROM almacen.requisicion_interna s LEFT JOIN almacen.area_ref a ON a.area_id=s.area_solicitante_id
            WHERE (@area IS NULL OR s.area_solicitante_id=@area)
              AND (@estado='TODAS' OR s.estado=@estado OR (@estado='PENDIENTES' AND s.estado IN ('SOLICITADA','AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL')))
              AND (@q='' OR strpos(lower(s.folio),lower(@q))>0 OR strpos(lower(coalesce(a.nombre,s.modulo_origen)),lower(@q))>0)
            ORDER BY CASE WHEN s.prioridad='URGENTE' THEN 0 ELSE 1 END,s.solicitado_en,s.id
            LIMIT @limite OFFSET @desde
            """);
        cmd.Parameters.AddWithValue("area",NpgsqlDbType.Uuid,(object?)q.AreaAutorizada??DBNull.Value);
        cmd.Parameters.AddWithValue("estado",q.Estado);cmd.Parameters.AddWithValue("q",q.Busqueda??"");
        cmd.Parameters.AddWithValue("limite",q.Tamano+1);cmd.Parameters.AddWithValue("desde",(q.Pagina-1)*q.Tamano);
        var filas=new List<ResumenSolicitud>();
        await using var r=await cmd.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))filas.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),
            r.GetFieldValue<DateTimeOffset>(6),r.IsDBNull(7)?null:r.GetFieldValue<DateTimeOffset>(7),r.GetInt32(8)));
        return new(filas.Take(q.Tamano).ToArray(),q.Pagina,filas.Count>q.Tamano);
    }
}
