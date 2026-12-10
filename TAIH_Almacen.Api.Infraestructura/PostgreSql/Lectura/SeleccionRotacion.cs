using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class SeleccionRotacion(NpgsqlDataSource replica) : ISeleccionRotacion
{
    public async Task<IReadOnlyList<CandidatoRotacion>> Consultar(SeleccionarRotacion solicitud,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT v.id,v.lote_id,v.ubicacion_id,l.caducidad,v.disponible,
                   greatest(d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada,0)
            FROM almacen.requisicion_detalle d JOIN almacen.requisicion_interna r ON r.id=d.requisicion_id
            JOIN almacen.articulo a ON a.id=d.articulo_id
            JOIN almacen.v_existencia_disponible v ON v.articulo_id=a.id
            JOIN almacen.ubicacion u ON u.id=v.ubicacion_id
            LEFT JOIN almacen.lote l ON l.id=v.lote_id
            WHERE d.id=@id AND r.estado IN ('AUTORIZADA','EN_SURTIDO') AND u.almacen='CENTRAL' AND u.activo
              AND EXISTS(SELECT FROM almacen.movimiento m WHERE m.articulo_id=v.articulo_id
                 AND m.lote_id IS NOT DISTINCT FROM v.lote_id AND m.ubicacion_id=v.ubicacion_id
                 AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA'))
              AND v.disponible>0 AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
              AND ((NOT a.controla_caducidad AND l.caducidad IS NULL) OR l.caducidad>almacen.fecha_operativa()+@dias)
            ORDER BY CASE WHEN a.controla_caducidad THEN l.caducidad END NULLS LAST,
              (SELECT min(m.ocurrido_en) FROM almacen.movimiento m WHERE m.articulo_id=v.articulo_id
               AND m.lote_id IS NOT DISTINCT FROM v.lote_id AND m.ubicacion_id=v.ubicacion_id
               AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA')) NULLS LAST,v.id
            """);
        cmd.Parameters.AddWithValue("id",solicitud.DetalleSolicitudId);
        cmd.Parameters.AddWithValue("dias",solicitud.DiasMinimosDestino);
        await using var filas=await cmd.ExecuteReaderAsync(ct);
        var resultado=new List<CandidatoRotacion>();
        decimal pendiente=-1;
        while(await filas.ReadAsync(ct))
        {
            if(pendiente<0) pendiente=filas.GetDecimal(5);
            if(pendiente==0) break;
            var disponible=filas.GetDecimal(4);
            var sugerida=Math.Min(disponible,pendiente);
            resultado.Add(new(filas.GetGuid(0),filas.IsDBNull(1)?null:filas.GetGuid(1),filas.GetGuid(2),
                filas.IsDBNull(3)?null:filas.GetFieldValue<DateOnly>(3),disponible,sugerida));
            pendiente-=sugerida;
        }
        return resultado;
    }
}
