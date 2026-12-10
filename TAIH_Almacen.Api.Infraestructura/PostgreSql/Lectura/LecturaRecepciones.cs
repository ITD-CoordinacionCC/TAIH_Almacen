using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaRecepciones(NpgsqlDataSource replica) : ILecturaRecepciones
{
    public async Task<ComprobanteRecepcion?> ConsultarComprobante(ConsultarComprobanteRecepcion consulta, CancellationToken cancelacion)
    {
        // Una sola consulta ve juntos la confirmacion y sus movimientos atomicos.
        const string sql = """
            SELECT r.id,r.folio,c.id_operacion,c.confirmado_por,c.confirmado_en,
                   m.id,cm.detalle_id,m.articulo_id,m.lote_id,m.ubicacion_id,m.cantidad,m.saldo_resultante
            FROM almacen.recepcion_confirmacion c
            JOIN almacen.recepcion r ON r.id=c.recepcion_id
            JOIN almacen.recepcion_confirmacion_movimiento cm ON cm.recepcion_id=c.recepcion_id
            JOIN almacen.movimiento m ON m.id=cm.movimiento_id
            WHERE c.recepcion_id=@id ORDER BY m.id
            """;
        await using var comando = replica.CreateCommand(sql);
        comando.Parameters.AddWithValue("id", consulta.RecepcionId);
        await using var filas = await comando.ExecuteReaderAsync(cancelacion);
        ComprobanteRecepcion? comprobante = null;
        var movimientos = new List<MovimientoRecepcion>();
        while (await filas.ReadAsync(cancelacion))
        {
            comprobante ??= new(filas.GetGuid(0), filas.GetString(1), filas.GetGuid(2), filas.GetGuid(3),
                filas.GetFieldValue<DateTimeOffset>(4), movimientos);
            movimientos.Add(new(filas.GetInt64(5), filas.GetGuid(6), filas.GetGuid(7),
                filas.IsDBNull(8) ? null : filas.GetGuid(8), filas.GetGuid(9), filas.GetDecimal(10), filas.GetDecimal(11)));
        }
        return comprobante;
    }

    public async Task<ValidacionRecepcion?> Consultar(ConsultarValidacionRecepcion consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT r.id,r.folio,r.estado,r.validada_por,r.validada_en,c.recepcion_id IS NOT NULL,
                   d.id,d.articulo_id,d.cantidad_recibida,d.cantidad_aceptada,d.cantidad_rechazada,d.cantidad_retenida,
                   d.motivo_diferencia,d.disposicion_diferencia,d.requiere_aceptacion_tecnica,d.aceptacion_tecnica,
                   d.dictamen_observacion,d.dictamen_evidencia,d.dictamen_por,d.dictamen_en
            FROM almacen.recepcion r
            LEFT JOIN almacen.recepcion_confirmacion c ON c.recepcion_id=r.id
            LEFT JOIN almacen.recepcion_detalle d ON d.recepcion_id=r.id
            WHERE r.id=@id ORDER BY d.id
            """;
        await using var cmd=replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id",consulta.RecepcionId);
        await using var filas=await cmd.ExecuteReaderAsync(cancelacion);
        ValidacionRecepcion? recepcion=null;
        var partidas=new List<PartidaValidada>();
        while (await filas.ReadAsync(cancelacion))
        {
            recepcion ??= new(filas.GetGuid(0), filas.GetString(1), filas.GetString(2), filas.IsDBNull(3) ? null : filas.GetGuid(3),
                filas.IsDBNull(4) ? null : filas.GetFieldValue<DateTimeOffset>(4), filas.GetBoolean(5), partidas);
            if (!filas.IsDBNull(6)) partidas.Add(new(filas.GetGuid(6), filas.GetGuid(7), filas.GetDecimal(8), filas.GetDecimal(9),
                filas.IsDBNull(10) ? null : filas.GetDecimal(10), filas.IsDBNull(11) ? null : filas.GetDecimal(11),
                filas.IsDBNull(12) ? null : filas.GetString(12), filas.IsDBNull(13) ? null : filas.GetString(13), filas.GetBoolean(14), filas.GetString(15),
                filas.IsDBNull(16) ? null : filas.GetString(16), filas.IsDBNull(17) ? null : filas.GetString(17),
                filas.IsDBNull(18) ? null : filas.GetGuid(18), filas.IsDBNull(19) ? null : filas.GetFieldValue<DateTimeOffset>(19)));
        }
        return recepcion;
    }
}
