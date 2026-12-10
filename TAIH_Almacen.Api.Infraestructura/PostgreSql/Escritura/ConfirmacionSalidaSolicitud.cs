using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class ConfirmacionSalidaSolicitud(NpgsqlDataSource principal) : IConfirmacionSalidaSolicitud
{
    private sealed record RegistroDespacho(Guid SolicitudId, LineaDespacho[] Lineas, ComprobanteDespacho Comprobante);

    public async Task<ComprobanteDespacho?> Confirmar(ConfirmarSalidaSolicitud despacho, CancellationToken ct)
    {
        await using var conexion = await principal.OpenConnectionAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var lineas = despacho.Lineas.OrderBy(l => l.ExistenciaId).ToArray();

        NpgsqlCommand Crear(string sql, LineaDespacho? linea = null)
        {
            var cmd = new NpgsqlCommand(sql, conexion, transaccion);
            cmd.Parameters.AddWithValue("solicitud", despacho.SolicitudId);
            cmd.Parameters.AddWithValue("salida", despacho.OperacionId);
            cmd.Parameters.AddWithValue("operador", despacho.OperadorId);
            if (linea is not null)
            {
                cmd.Parameters.AddWithValue("existencia", linea.ExistenciaId);
                cmd.Parameters.AddWithValue("cantidad", linea.Cantidad);
                cmd.Parameters.AddWithValue("presentacion", NpgsqlDbType.Uuid, (object?)linea.PresentacionId ?? DBNull.Value);
            }
            return cmd;
        }

        await using (var bloqueo = Crear("SELECT pg_advisory_xact_lock(hashtextextended(CAST(@salida AS text), 19))"))
            await bloqueo.ExecuteNonQueryAsync(ct);

        await using (var anterior = Crear("""
            SELECT detalle::text FROM almacen.bitacora
            WHERE entidad_id = @salida AND accion = 'DESPACHO_CONFIRMADO' AND entidad = 'salida'
            """))
        {
            if (await anterior.ExecuteScalarAsync(ct) is string json)
            {
                var registro = JsonSerializer.Deserialize<RegistroDespacho>(json)
                    ?? throw new InvalidOperationException("El comprobante previo no es valido.");
                if (registro.SolicitudId != despacho.SolicitudId || !registro.Lineas.SequenceEqual(lineas))
                    throw new DespachoInvalidoException("La operacion ya se uso con datos distintos.");
                return registro.Comprobante;
            }
        }

        Guid destino;
        string modulo;
        await using (var solicitud = Crear("""
            SELECT estado, area_solicitante_id, modulo_origen FROM almacen.requisicion_interna
            WHERE id = @solicitud FOR UPDATE
            """))
        {
            await using var lector = await solicitud.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            if (lector.GetString(0) is not ("AUTORIZADA" or "EN_SURTIDO" or "SURTIDA_PARCIAL"))
                throw new DespachoInvalidoException("La solicitud no admite despachos.");
            destino = lector.GetGuid(1);
            modulo = lector.GetString(2);
        }

        var folio = $"SAL-{despacho.OperacionId:N}"[..20].ToUpperInvariant();
        DateTime fecha;
        await using (var salida = Crear("""
            INSERT INTO almacen.salida (id, folio, tipo, requisicion_id, area_destino_id, entregado_por)
            VALUES (@salida, @folio, 'SURTIMIENTO', @solicitud, @destino, @operador)
            ON CONFLICT DO NOTHING
            RETURNING salida_en
            """))
        {
            salida.Parameters.AddWithValue("folio", folio);
            salida.Parameters.AddWithValue("destino", destino);
            if (await salida.ExecuteScalarAsync(ct) is not DateTime registrada)
                throw new DespachoInvalidoException("El identificador o folio de salida ya existe.");
            fecha = registrada;
        }

        foreach (var linea in lineas)
        {
            await using var bloqueo = Crear("SELECT id FROM almacen.existencia WHERE id = @existencia FOR UPDATE", linea);
            if (await bloqueo.ExecuteScalarAsync(ct) is null)
                throw new DespachoInvalidoException("La existencia indicada no existe.");
        }

        var empaques = new List<EmpaqueDespachado>();
        var lineasBase = new List<LineaDespacho>();
        foreach (var linea in lineas)
        {
            if (linea.PresentacionId is not Guid presentacion)
            {
                lineasBase.Add(linea);
                continue;
            }
            if (modulo is not ("FARMACIA" or "FAR"))
                throw new DespachoInvalidoException("El despacho por empaque corresponde a solicitudes de Farmacia.");

            await using var equivalencia = Crear("""
                SELECT p.clave, COALESCE(d.unidades_por_empaque_solicitado, p.unidades_base)
                FROM almacen.presentacion_articulo p
                JOIN almacen.existencia e ON e.articulo_id = p.articulo_id
                JOIN almacen.requisicion_detalle d ON d.articulo_id = e.articulo_id AND d.requisicion_id = @solicitud
                WHERE p.id = @presentacion AND e.id = @existencia
                  AND (d.clave_presentacion_solicitada IS NULL OR d.clave_presentacion_solicitada = p.clave)
                FOR SHARE OF p
                """, linea);

            await using var lector = await equivalencia.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                throw new DespachoInvalidoException("La presentacion no corresponde al articulo de la existencia.");

            var factor = lector.GetDecimal(1);
            var cantidadBase = factor * linea.Cantidad;
            if (cantidadBase > 9999999999.99m || decimal.Round(cantidadBase, 2) != cantidadBase)
                throw new DespachoInvalidoException("La equivalencia excede el rango de cantidades admitidas.");

            empaques.Add(new(linea.ExistenciaId, lector.GetString(0), linea.Cantidad, factor, cantidadBase));
            lineasBase.Add(linea with { Cantidad = cantidadBase });
        }

        foreach (var linea in lineasBase)
        {
            // La restriccion de existencias comprueba las reservas antes de cada descuento.
            // Si el despacho falla, se revierten ambos cambios en la misma transaccion.
            await using (var consumir = Crear(SqlConsumirReservas, linea))
                await consumir.ExecuteNonQueryAsync(ct);

            await using var aplicar = Crear(SqlDespacharLinea, linea);
            if (await aplicar.ExecuteNonQueryAsync(ct) != 1)
                throw new DespachoInvalidoException("La partida supera lo autorizado o el saldo elegible, o tiene una reserva vencida.");
        }

        decimal pendiente;
        await using (var cierre = Crear("""
            WITH saldo AS (
                SELECT COALESCE(SUM(COALESCE(cantidad_autorizada, 0) - cantidad_surtida - cantidad_cerrada), 0) AS pendiente
                FROM almacen.requisicion_detalle WHERE requisicion_id = @solicitud
            )
            UPDATE almacen.requisicion_interna
            SET estado = CASE WHEN saldo.pendiente = 0 AND NOT EXISTS (SELECT 1 FROM almacen.requisicion_detalle WHERE requisicion_id = @solicitud AND cantidad_cerrada > 0) THEN 'SURTIDA' ELSE 'SURTIDA_PARCIAL' END
            FROM saldo WHERE id = @solicitud RETURNING saldo.pendiente
            """))
            pendiente = (decimal)(await cierre.ExecuteScalarAsync(ct))!;

        var comprobante = new ComprobanteDespacho(despacho.OperacionId, folio, destino, fecha,
            lineasBase.Sum(l => l.Cantidad), pendiente, empaques.Count == 0 ? null : empaques);
        await using (var bitacora = Crear("""
            SELECT almacen.registrar_bitacora_operativa(@operador, 'DESPACHO_CONFIRMADO', 'salida', @salida, @detalle)
            """))
        {
            bitacora.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
                JsonSerializer.Serialize(new RegistroDespacho(despacho.SolicitudId, lineas, comprobante)));
            await bitacora.ExecuteNonQueryAsync(ct);
        }

        await transaccion.CommitAsync(ct);
        return comprobante;
    }

    private const string SqlConsumirReservas = """
        WITH propias AS (
            SELECT r.id, r.cantidad, r.vence_en,
                   COALESCE(SUM(r.cantidad) OVER (ORDER BY r.vence_en NULLS LAST, r.id
                     ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS anterior
            FROM almacen.reserva_inventario r
            JOIN almacen.requisicion_detalle d ON d.id = r.requisicion_detalle_id
            WHERE d.requisicion_id = @solicitud AND r.existencia_id = @existencia AND r.estado = 'ACTIVA'
              AND d.articulo_id = (SELECT articulo_id FROM almacen.existencia WHERE id = @existencia)
        )
        UPDATE almacen.reserva_inventario r
        SET estado = CASE WHEN @cantidad - p.anterior >= p.cantidad THEN 'CONSUMIDA' ELSE r.estado END,
            cantidad = CASE WHEN @cantidad - p.anterior < p.cantidad
                       THEN r.cantidad - (@cantidad - p.anterior) ELSE r.cantidad END
        FROM propias p
        WHERE r.id = p.id AND p.anterior < @cantidad
          AND NOT EXISTS (SELECT 1 FROM propias WHERE vence_en <= now())
        """;

    private const string SqlDespacharLinea = """
        WITH elegible AS (
            SELECT d.id AS partida, e.id, e.articulo_id, e.lote_id, e.ubicacion_id,
                   e.disponible, e.cantidad, e.cuarentena, e.reservada
            FROM almacen.v_existencia_disponible e
            JOIN almacen.requisicion_detalle d ON d.articulo_id = e.articulo_id
            JOIN almacen.articulo a ON a.id = e.articulo_id
            JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
            LEFT JOIN almacen.lote l ON l.id = e.lote_id
            WHERE e.id = @existencia AND d.requisicion_id = @solicitud
              AND (d.clave_presentacion_solicitada IS NULL OR @presentacion IS NOT NULL)
              AND d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada >= @cantidad
              AND u.activo AND u.almacen = 'CENTRAL' AND a.activo
              AND (NOT a.controla_caducidad OR l.caducidad > CURRENT_DATE)
        ), saldo AS (
            UPDATE almacen.existencia x
            SET cantidad = x.cantidad - @cantidad, version = x.version + 1, actualizado_en = now()
            FROM elegible e
            WHERE x.id = e.id
              AND NOT EXISTS (
                  SELECT 1 FROM almacen.reserva_inventario r WHERE r.requisicion_detalle_id = e.partida
                    AND r.existencia_id = e.id AND r.estado = 'ACTIVA' AND r.vence_en <= now()
              )
              AND e.cantidad - e.cuarentena - e.reservada >= @cantidad
            RETURNING x.id, x.cantidad, e.partida, e.articulo_id, e.lote_id, e.ubicacion_id
        ), actualiza_partida AS (
            UPDATE almacen.requisicion_detalle d
            SET cantidad_surtida = d.cantidad_surtida + @cantidad
            FROM saldo s WHERE d.id = s.partida
            RETURNING d.id
        ), detalle AS (
            INSERT INTO almacen.salida_detalle (salida_id, articulo_id, lote_id, ubicacion_id, cantidad)
            SELECT @salida, articulo_id, lote_id, ubicacion_id, @cantidad FROM saldo
            RETURNING id
        )
        INSERT INTO almacen.movimiento
            (tipo, articulo_id, lote_id, ubicacion_id, cantidad, saldo_resultante,
             referencia_tipo, referencia_id, usuario_id)
        SELECT 'SALIDA', articulo_id, lote_id, ubicacion_id, @cantidad, cantidad, 'SALIDA', @salida, @operador
        FROM saldo
        """;
}