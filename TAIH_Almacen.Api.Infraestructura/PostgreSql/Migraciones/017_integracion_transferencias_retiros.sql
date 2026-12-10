BEGIN;
-- Si ambos sistemas ya acreditaron un traslado antes de integrarse, detener y
-- conciliar; nunca corregir el saldo historico mediante una resta inferida.
DO $$ BEGIN
 IF EXISTS(SELECT FROM almacen.importacion_transferencia it
   JOIN almacen.recepcion_confirmacion rc ON rc.recepcion_id=it.recepcion_id
   JOIN almacen.movimiento m ON m.referencia_id=it.transferencia_id
     AND m.referencia_tipo='TRANSFERENCIA' AND m.tipo='TRASPASO_ENTRADA') THEN
   RAISE EXCEPTION 'Hay transferencias con entradas por ambos caminos; conciliar antes de aplicar 017';
 END IF;
END $$;
-- No se infiere una segunda entrada para los traslados historicos.
-- Normalizar solo etiquetas respaldadas por la autorizacion con IDs de ubicacion.
UPDATE almacen.transferencia t SET origen=o.almacen,destino=d.almacen
FROM almacen.bitacora b JOIN almacen.ubicacion o ON o.id::text=b.detalle->>'OrigenId'
JOIN almacen.ubicacion d ON d.id::text=b.detalle->>'DestinoId'
WHERE b.entidad='transferencia' AND b.accion='TRANSFERENCIA_AUTORIZADA' AND b.entidad_id=t.id
 AND t.estado IN ('PREPARADA','DESPACHADA');
-- Sincronizar solo metadatos de las recepciones CU-07 ya confirmadas.
-- No repetir movimientos ni tocar existencias o notificaciones historicas.
UPDATE almacen.transferencia_detalle td SET cantidad_recibida=(
 SELECT coalesce(sum(rd.cantidad_aceptada),0) FROM almacen.importacion_transferencia it
 JOIN almacen.recepcion_confirmacion rc ON rc.recepcion_id=it.recepcion_id
 JOIN almacen.recepcion_detalle rd ON rd.recepcion_id=it.recepcion_id
 LEFT JOIN almacen.lote l ON l.id=td.lote_id
 WHERE it.transferencia_id=td.transferencia_id AND rd.articulo_id=td.articulo_id
   AND nullif(rd.lote,'') IS NOT DISTINCT FROM l.lote)
WHERE EXISTS(SELECT FROM almacen.importacion_transferencia it JOIN almacen.recepcion_confirmacion rc ON rc.recepcion_id=it.recepcion_id
 WHERE it.transferencia_id=td.transferencia_id);
UPDATE almacen.transferencia t SET estado=CASE WHEN EXISTS(SELECT FROM almacen.transferencia_detalle td
 WHERE td.transferencia_id=t.id AND td.cantidad_recibida<td.cantidad_enviada) THEN 'RECIBIDA' ELSE 'CONCILIADA' END
WHERE EXISTS(SELECT FROM almacen.importacion_transferencia it JOIN almacen.recepcion_confirmacion rc ON rc.recepcion_id=it.recepcion_id
 WHERE it.transferencia_id=t.id);
CREATE OR REPLACE FUNCTION almacen.confirmar_recepcion(p_recepcion uuid, p_operacion uuid, p_usuario uuid)
RETURNS uuid LANGUAGE plpgsql SET search_path = almacen, pg_temp AS $$
DECLARE v_previa recepcion_confirmacion%ROWTYPE; v_recepcion recepcion%ROWTYPE;
        v_partida record; v_lote uuid; v_caducidad date; v_saldo numeric; v_movimiento bigint;
        v_solicitud jsonb := jsonb_build_object('recepcionId', p_recepcion, 'usuarioId', p_usuario);
BEGIN
    IF p_recepcion IS NULL OR p_operacion IS NULL OR p_usuario IS NULL THEN
        RAISE EXCEPTION 'Datos de confirmacion incompletos' USING ERRCODE = 'P0001';
    END IF;
    -- Orden comun con CU-25: traslado, operacion, recepcion, existencias.
    PERFORM t.id FROM transferencia t JOIN importacion_transferencia it ON it.transferencia_id=t.id
      WHERE it.recepcion_id=p_recepcion FOR UPDATE OF t;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_operacion::text, 0));
    SELECT * INTO v_previa FROM recepcion_confirmacion WHERE id_operacion = p_operacion;
    IF FOUND THEN
        IF v_previa.solicitud <> v_solicitud THEN RAISE EXCEPTION 'Identificador reutilizado con datos distintos' USING ERRCODE = 'P0001'; END IF;
        RETURN v_previa.recepcion_id;
    END IF;
    SELECT * INTO v_recepcion FROM recepcion WHERE id = p_recepcion FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Recepcion inexistente' USING ERRCODE = 'P0001'; END IF;
    IF EXISTS (SELECT 1 FROM recepcion_confirmacion WHERE recepcion_id = p_recepcion) THEN
        RAISE EXCEPTION 'Recepcion ya confirmada con otra operacion' USING ERRCODE = 'P0001';
    END IF;
    -- Serializar confirmaciones de una misma entrega antes de recalcular su estado.
    IF v_recepcion.entrega_prevista_id IS NOT NULL THEN
        PERFORM 1 FROM entrega_prevista WHERE id=v_recepcion.entrega_prevista_id AND estado <> 'CANCELADA' FOR UPDATE;
        IF NOT FOUND THEN RAISE EXCEPTION 'Entrega prevista cancelada o inexistente' USING ERRCODE='P0001'; END IF;
    END IF;
    IF EXISTS (SELECT 1 FROM movimiento WHERE referencia_tipo='RECEPCION' AND referencia_id=p_recepcion AND tipo IN ('ENTRADA','TRASPASO_ENTRADA')) THEN
        RAISE EXCEPTION 'Recepcion con movimientos previos; requiere conciliacion' USING ERRCODE = 'P0001';
    END IF;
    IF v_recepcion.validada_en IS NULL OR NOT EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND cantidad_aceptada>0)
       OR EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND
           (cantidad_rechazada IS NULL OR cantidad_retenida IS NULL OR (cantidad_aceptada>0 AND ubicacion_destino_id IS NULL)
            OR (cantidad_aceptada>0 AND requiere_aceptacion_tecnica AND aceptacion_tecnica <> 'ACEPTADA'))) THEN
        RAISE EXCEPTION 'Recepcion no validada o no elegible' USING ERRCODE = 'P0001';
    END IF;
    INSERT INTO recepcion_confirmacion(id_operacion, recepcion_id, solicitud, confirmado_por)
        VALUES(p_operacion, p_recepcion, v_solicitud, p_usuario);
    FOR v_partida IN SELECT d.*, a.controla_lote, a.controla_caducidad, a.activo AS articulo_activo, u.activo AS ubicacion_activa
        FROM recepcion_detalle d JOIN articulo a ON a.id=d.articulo_id LEFT JOIN ubicacion u ON u.id=d.ubicacion_destino_id
        WHERE d.recepcion_id=p_recepcion AND d.cantidad_aceptada>0 ORDER BY d.articulo_id,d.ubicacion_destino_id,d.id LOOP
        IF NOT v_partida.articulo_activo OR NOT coalesce(v_partida.ubicacion_activa,false)
           OR (v_partida.controla_lote AND nullif(btrim(v_partida.lote),'') IS NULL)
           OR (v_partida.controla_caducidad AND (v_partida.caducidad IS NULL OR v_partida.caducidad <= current_date)) THEN
           RAISE EXCEPTION 'Articulo, lote o ubicacion no elegible' USING ERRCODE = 'P0001';
        END IF;
        v_lote := NULL;
        IF nullif(btrim(v_partida.lote),'') IS NOT NULL THEN
            INSERT INTO lote (articulo_id,lote,caducidad) VALUES(v_partida.articulo_id,v_partida.lote,v_partida.caducidad)
                ON CONFLICT (articulo_id,lote) DO NOTHING;
            SELECT id, caducidad INTO v_lote, v_caducidad FROM lote WHERE articulo_id=v_partida.articulo_id AND lote=v_partida.lote FOR UPDATE;
            IF v_caducidad IS DISTINCT FROM v_partida.caducidad THEN RAISE EXCEPTION 'Caducidad incompatible con lote existente' USING ERRCODE = 'P0001'; END IF;
        END IF;
        INSERT INTO existencia (articulo_id,lote_id,ubicacion_id,cantidad)
            VALUES(v_partida.articulo_id,v_lote,v_partida.ubicacion_destino_id,v_partida.cantidad_aceptada)
            ON CONFLICT ON CONSTRAINT ux_existencia DO UPDATE SET cantidad=existencia.cantidad+EXCLUDED.cantidad,
                version=existencia.version+1, actualizado_en=now() RETURNING cantidad INTO v_saldo;
        INSERT INTO movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
            VALUES('ENTRADA',v_partida.articulo_id,v_lote,v_partida.ubicacion_destino_id,v_partida.cantidad_aceptada,v_saldo,'RECEPCION',p_recepcion,p_usuario)
            RETURNING id INTO v_movimiento;
        INSERT INTO recepcion_confirmacion_movimiento(recepcion_id,detalle_id,movimiento_id) VALUES(p_recepcion,v_partida.id,v_movimiento);
    END LOOP;
    IF v_recepcion.entrega_prevista_id IS NOT NULL THEN
        UPDATE entrega_prevista e SET estado = CASE
            WHEN NOT EXISTS (
                SELECT 1 FROM entrega_prevista_detalle d WHERE d.entrega_id=e.id AND d.cantidad > coalesce((
                    SELECT sum(m.cantidad) FROM recepcion r
                    JOIN recepcion_confirmacion c ON c.recepcion_id=r.id
                    JOIN recepcion_confirmacion_movimiento cm ON cm.recepcion_id=r.id
                    JOIN recepcion_detalle rd ON rd.id=cm.detalle_id AND rd.recepcion_id=r.id
                    JOIN movimiento m ON m.id=cm.movimiento_id
                    WHERE r.entrega_prevista_id=e.id AND rd.articulo_id=d.articulo_id),0)
            ) THEN 'RECIBIDA' ELSE 'PARCIAL' END
        WHERE e.id=v_recepcion.entrega_prevista_id;
    END IF;
    RETURN p_recepcion;
END $$;

CREATE FUNCTION almacen.conciliar_transferencia_confirmada() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE traslado uuid;
BEGIN
 SELECT transferencia_id INTO traslado FROM importacion_transferencia WHERE recepcion_id=NEW.recepcion_id;
 IF NOT FOUND THEN RETURN NEW; END IF;
 UPDATE transferencia_detalle td SET cantidad_recibida=(
   SELECT coalesce(sum(rd.cantidad_aceptada),0) FROM recepcion_detalle rd
   LEFT JOIN lote l ON l.id=td.lote_id
   WHERE rd.recepcion_id=NEW.recepcion_id AND rd.articulo_id=td.articulo_id
     AND nullif(rd.lote,'') IS NOT DISTINCT FROM l.lote)
 WHERE td.transferencia_id=traslado;
 UPDATE transferencia SET estado=CASE WHEN EXISTS(SELECT FROM transferencia_detalle
   WHERE transferencia_id=traslado AND cantidad_recibida<cantidad_enviada) THEN 'RECIBIDA' ELSE 'CONCILIADA' END
 WHERE id=traslado;
 INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload,correlation_id)
 SELECT 'transferencia',traslado,CASE WHEN estado='CONCILIADA' THEN 'almacen.transferencia.conciliada'
 ELSE 'almacen.transferencia.diferencia_detectada' END,
 jsonb_build_object('transferenciaId',traslado,'recepcionId',NEW.recepcion_id,'estado',estado),traslado
 FROM transferencia WHERE id=traslado;
 RETURN NEW;
END $$;
-- Debe correr al terminar la sentencia de confirmacion, cuando ya existen todos los movimientos.
CREATE CONSTRAINT TRIGGER transferencia_confirmada AFTER INSERT ON almacen.recepcion_confirmacion
DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION almacen.conciliar_transferencia_confirmada();
REVOKE ALL ON FUNCTION almacen.conciliar_transferencia_confirmada() FROM PUBLIC;


-- El cierre administrativo no rehabilita el lote.
CREATE FUNCTION almacen.impedir_movimiento_lote_retirado()
RETURNS trigger LANGUAGE plpgsql SET search_path = almacen, pg_temp AS $$
BEGIN
    IF NEW.lote_id IS NULL THEN
        RETURN NEW;
    END IF;

    IF TG_TABLE_NAME = 'existencia' AND TG_OP = 'UPDATE' THEN
        IF NEW.lote_id IS NOT DISTINCT FROM OLD.lote_id AND NEW.cantidad <= OLD.cantidad THEN
            RETURN NEW;
        END IF;
    END IF;

    IF TG_TABLE_NAME = 'movimiento' THEN
        IF NEW.tipo NOT IN ('SALIDA','TRASPASO_SALIDA') THEN
            RETURN NEW;
        END IF;
    END IF;

    IF NOT pg_try_advisory_xact_lock_shared(hashtextextended(NEW.lote_id::text, 32)) THEN
        RAISE EXCEPTION 'El retiro del lote se esta procesando' USING ERRCODE = 'P0001';
    END IF;

    IF EXISTS (
        SELECT 1 FROM bitacora WHERE entidad = 'lote' AND entidad_id = NEW.lote_id
          AND accion = 'RETIRO_LOTE_INICIADO'
    ) THEN
        RAISE EXCEPTION 'El lote esta retirado y no admite entradas a disponible ni despachos'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END $$;

CREATE TRIGGER retiro_bloquea_entradas
BEFORE INSERT OR UPDATE OF cantidad, lote_id ON almacen.existencia
FOR EACH ROW EXECUTE FUNCTION almacen.impedir_movimiento_lote_retirado();

CREATE TRIGGER retiro_bloquea_despachos
BEFORE INSERT ON almacen.movimiento
FOR EACH ROW EXECUTE FUNCTION almacen.impedir_movimiento_lote_retirado();


REVOKE ALL ON FUNCTION almacen.impedir_movimiento_lote_retirado() FROM PUBLIC;
COMMIT;
