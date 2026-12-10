using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroRetiroLote(NpgsqlDataSource principal) : IRetiroLote
{
    public async Task<RetiroLote?> Iniciar(IniciarRetiroLote retiro, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("lote", retiro.LoteId);
            cmd.Parameters.AddWithValue("operador", retiro.Operador);
            cmd.Parameters.AddWithValue("motivo", retiro.Motivo);
            return cmd;
        }

        await using (var candado = Crear("SELECT pg_advisory_xact_lock(hashtextextended(CAST(@lote AS text), 32))"))
            await candado.ExecuteNonQueryAsync(ct);

        string clave;
        await using (var buscar = Crear("SELECT lote FROM almacen.lote WHERE id = @lote FOR NO KEY UPDATE"))
        {
            if (await buscar.ExecuteScalarAsync(ct) is not string lote)
                return null;
            clave = lote;
        }

        await using (var previo = Crear("""
            SELECT detalle -> 'Resultado' FROM almacen.bitacora
            WHERE entidad = 'lote' AND entidad_id = @lote AND accion = 'RETIRO_LOTE_INICIADO'
            """))
            if (await previo.ExecuteScalarAsync(ct) is string json)
                return JsonSerializer.Deserialize<RetiroLote>(json);

        await using (var bloqueo = Crear("""
            SELECT id FROM almacen.existencia WHERE lote_id = @lote ORDER BY id FOR UPDATE
            """))
            await bloqueo.ExecuteNonQueryAsync(ct);

        decimal liberadas;
        await using (var liberar = Crear("""
            WITH reservas AS (
                UPDATE almacen.reserva_inventario r SET estado = 'LIBERADA'
                FROM almacen.existencia e
                WHERE e.id = r.existencia_id AND e.lote_id = @lote AND r.estado = 'ACTIVA'
                RETURNING r.cantidad
            )
            SELECT COALESCE(SUM(cantidad), 0) FROM reservas
            """))
            liberadas = (decimal)(await liberar.ExecuteScalarAsync(ct))!;

        decimal retenida;
        await using (var retener = Crear("""
            WITH bloqueadas AS (
                INSERT INTO almacen.cuarentena (existencia_id, cantidad, motivo, registrado_por)
                SELECT e.id, e.cantidad - e.cuarentena, @motivo, @operador
                FROM almacen.v_existencia_disponible e
                WHERE e.lote_id = @lote AND e.cantidad > e.cuarentena
                RETURNING cantidad
            )
            SELECT COALESCE(SUM(cantidad), 0) FROM bloqueadas
            """))
            retenida = (decimal)(await retener.ExecuteScalarAsync(ct))!;

        JsonElement trazabilidad;
        await using (var rastrear = Crear("""
            SELECT jsonb_build_object(
                'movimientos', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object(
                        'tipo', m.tipo, 'cantidad', m.cantidad,
                        'referenciaTipo', m.referencia_tipo, 'referenciaId', m.referencia_id,
                        'fecha', m.ocurrido_en
                    ) ORDER BY m.id) FROM almacen.movimiento m WHERE m.lote_id = @lote
                ), '[]'::jsonb),
                'existencias', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object('ubicacion', u.clave,
                        'fisica', e.cantidad, 'retenida', e.cuarentena) ORDER BY u.clave)
                    FROM almacen.v_existencia_disponible e
                    JOIN almacen.ubicacion u ON u.id = e.ubicacion_id WHERE e.lote_id = @lote
                ), '[]'::jsonb),
                'destinos', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object('areaId', s.area_destino_id,
                        'salida', s.folio, 'partidaSalidaId', d.id, 'enviada', d.cantidad,
                        'recuperada', COALESCE(r.total, 0), 'localizada', NULL,
                        'pendiente', GREATEST(d.cantidad - COALESCE(r.total, 0), 0))
                        ORDER BY s.folio, d.id)
                    FROM almacen.salida_detalle d JOIN almacen.salida s ON s.id = d.salida_id
                    LEFT JOIN LATERAL (
                        SELECT SUM(v.cantidad) AS total
                        FROM almacen.bitacora b JOIN almacen.devolucion_area v ON v.id = b.entidad_id
                        WHERE b.entidad = 'devolucion_area' AND b.accion = 'DEVOLUCION_INTERNA'
                          AND b.detalle ->> 'partidaSalidaId' = d.id::text
                    ) r ON true
                    WHERE d.lote_id = @lote AND s.tipo = 'SURTIMIENTO'
                ), '[]'::jsonb),
                'traslados', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object('folio', t.folio, 'destino', t.destino,
                        'estado', t.estado, 'enviada', d.cantidad_enviada, 'recibida', d.cantidad_recibida)
                        ORDER BY t.folio)
                    FROM almacen.transferencia_detalle d JOIN almacen.transferencia t ON t.id = d.transferencia_id
                    WHERE d.lote_id = @lote AND t.estado IN ('DESPACHADA','RECIBIDA','CONCILIADA')
                ), '[]'::jsonb)
            )::text
            """))
            trazabilidad = JsonSerializer.Deserialize<JsonElement>((string)(await rastrear.ExecuteScalarAsync(ct))!);

        var resultado = new RetiroLote(retiro.LoteId, clave, retenida, liberadas, trazabilidad);
        await using var registrar = Crear("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, 'RETIRO_LOTE_INICIADO', 'lote', @lote, @detalle);
            INSERT INTO almacen.outbox_evento (agregado_tipo, agregado_id, tipo_evento, payload, correlation_id)
            VALUES ('lote', @lote, 'almacen.lote.retiro_iniciado', @payload, @lote);
            """);
        registrar.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new { retiro.Motivo, Resultado = resultado }));
        registrar.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new { retiro.LoteId, Lote = clave, retiro.Motivo, Trazabilidad = trazabilidad }));
        await registrar.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return resultado;
    }
}