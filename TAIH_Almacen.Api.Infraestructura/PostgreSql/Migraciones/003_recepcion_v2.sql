BEGIN;

-- Evita cambios concurrentes entre la inspeccion de antecedentes y la migracion.
LOCK TABLE almacen.recepcion, almacen.movimiento IN SHARE ROW EXCLUSIVE MODE;
-- No inferir si movimientos anteriores representan una confirmacion completa.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM almacen.movimiento m JOIN almacen.recepcion r ON r.id = m.referencia_id
               WHERE m.referencia_tipo = 'RECEPCION' AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA')) THEN
        RAISE EXCEPTION 'Hay recepciones con movimientos previos; conciliar antes de migrar';
    END IF;
END $$;

-- La validacion y la confirmacion son operaciones distintas. Los registros
-- anteriores conservan NULL y no se consideran validados ni confirmados.
ALTER TABLE almacen.recepcion
    ADD COLUMN validada_en timestamptz,
    ADD COLUMN validada_por uuid;
ALTER TABLE almacen.recepcion ADD CONSTRAINT ck_recepcion_validada
    CHECK ((validada_en IS NULL) = (validada_por IS NULL));
ALTER TABLE almacen.recepcion_detalle
    ADD COLUMN cantidad_rechazada numeric(12,2),
    ADD COLUMN cantidad_retenida numeric(12,2),
    ADD COLUMN motivo_diferencia text,
    ADD COLUMN disposicion_diferencia text,
    ADD COLUMN requiere_aceptacion_tecnica boolean NOT NULL DEFAULT false,
    ADD COLUMN aceptacion_tecnica text NOT NULL DEFAULT 'NO_REQUERIDA',
    ADD COLUMN dictamen_observacion text,
    ADD COLUMN dictamen_evidencia text,
    ADD COLUMN dictamen_por uuid,
    ADD COLUMN dictamen_en timestamptz;
ALTER TABLE almacen.recepcion_detalle ADD CONSTRAINT ck_recepcion_detalle_clasificacion
    CHECK ((cantidad_rechazada IS NULL AND cantidad_retenida IS NULL)
        OR (cantidad_rechazada IS NOT NULL AND cantidad_retenida IS NOT NULL
            AND cantidad_rechazada >= 0 AND cantidad_retenida >= 0
            AND cantidad_aceptada + cantidad_rechazada + cantidad_retenida = cantidad_recibida));
ALTER TABLE almacen.recepcion_detalle ADD CONSTRAINT ck_recepcion_detalle_dictamen
    CHECK (aceptacion_tecnica IN ('NO_REQUERIDA','PENDIENTE','ACEPTADA','RECHAZADA')
       AND ((NOT requiere_aceptacion_tecnica AND aceptacion_tecnica = 'NO_REQUERIDA')
         OR (requiere_aceptacion_tecnica AND aceptacion_tecnica <> 'NO_REQUERIDA')));

-- Un resultado por operacion y como maximo una confirmacion por recepcion.
CREATE TABLE almacen.recepcion_confirmacion (
    id_operacion uuid PRIMARY KEY,
    recepcion_id uuid NOT NULL UNIQUE REFERENCES almacen.recepcion(id),
    solicitud jsonb NOT NULL,
    confirmado_por uuid NOT NULL,
    confirmado_en timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE almacen.recepcion_confirmacion_movimiento (
    recepcion_id uuid NOT NULL REFERENCES almacen.recepcion(id),
    detalle_id uuid NOT NULL REFERENCES almacen.recepcion_detalle(id),
    movimiento_id bigint NOT NULL UNIQUE REFERENCES almacen.movimiento(id),
    PRIMARY KEY (recepcion_id, detalle_id)
);
GRANT SELECT ON almacen.recepcion_confirmacion, almacen.recepcion_confirmacion_movimiento TO almacen_lector;
GRANT SELECT, INSERT ON almacen.recepcion_confirmacion, almacen.recepcion_confirmacion_movimiento TO almacen_escritor;

-- CU-06: el documento contiene todas las partidas de la recepcion.
CREATE FUNCTION almacen.validar_recepcion(p_recepcion uuid, p_usuario uuid, p_partidas jsonb)
RETURNS void LANGUAGE plpgsql SET search_path = almacen, pg_temp AS $$
DECLARE v_item jsonb; v_detalle recepcion_detalle%ROWTYPE; v_count integer := 0;
BEGIN
    IF p_usuario IS NULL OR jsonb_typeof(p_partidas) IS DISTINCT FROM 'array' OR jsonb_array_length(p_partidas) = 0 THEN
        RAISE EXCEPTION 'Datos de validacion incompletos' USING ERRCODE = 'P0001';
    END IF;
    PERFORM 1 FROM recepcion WHERE id = p_recepcion FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Recepcion inexistente' USING ERRCODE = 'P0001'; END IF;
    IF EXISTS (SELECT 1 FROM recepcion_confirmacion WHERE recepcion_id = p_recepcion) THEN
        RAISE EXCEPTION 'Recepcion ya confirmada' USING ERRCODE = 'P0001';
    END IF;
    IF (SELECT count(*) FROM recepcion_detalle WHERE recepcion_id = p_recepcion) <> jsonb_array_length(p_partidas)
       OR (SELECT count(DISTINCT x->>'detalleId') FROM jsonb_array_elements(p_partidas) x) <> jsonb_array_length(p_partidas) THEN
        RAISE EXCEPTION 'Debe validar todas las partidas una sola vez' USING ERRCODE = 'P0001';
    END IF;
    FOR v_item IN SELECT value FROM jsonb_array_elements(p_partidas) LOOP
        SELECT * INTO v_detalle FROM recepcion_detalle WHERE id = (v_item->>'detalleId')::uuid AND recepcion_id = p_recepcion FOR UPDATE;
        IF NOT FOUND THEN RAISE EXCEPTION 'Partida inexistente' USING ERRCODE = 'P0001'; END IF;
        IF (v_item->>'aceptada') IS NULL OR (v_item->>'rechazada') IS NULL OR (v_item->>'retenida') IS NULL
           OR (v_item->>'aceptada')::numeric < 0 OR (v_item->>'rechazada')::numeric < 0 OR (v_item->>'retenida')::numeric < 0
           OR (v_item->>'aceptada')::numeric + (v_item->>'rechazada')::numeric + (v_item->>'retenida')::numeric <> v_detalle.cantidad_recibida
           OR ((v_item->>'rechazada')::numeric + (v_item->>'retenida')::numeric > 0 AND
               (nullif(btrim(v_item->>'motivo'), '') IS NULL OR nullif(btrim(v_item->>'disposicion'), '') IS NULL)) THEN
           RAISE EXCEPTION 'Clasificacion invalida' USING ERRCODE = 'P0001';
        END IF;
        UPDATE recepcion_detalle SET cantidad_aceptada = (v_item->>'aceptada')::numeric,
            cantidad_rechazada = (v_item->>'rechazada')::numeric, cantidad_retenida = (v_item->>'retenida')::numeric,
            motivo_diferencia = v_item->>'motivo', disposicion_diferencia = v_item->>'disposicion'
            WHERE id = v_detalle.id;
        v_count := v_count + 1;
    END LOOP;
    UPDATE recepcion SET validada_en = now(), validada_por = p_usuario,
        estado = CASE WHEN NOT EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND cantidad_aceptada>0)
                           AND EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND cantidad_retenida>0) THEN 'EN_VERIFICACION'
                      WHEN NOT EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND cantidad_aceptada>0) THEN 'RECHAZADA'
                      WHEN EXISTS (SELECT 1 FROM recepcion_detalle WHERE recepcion_id=p_recepcion AND (cantidad_rechazada>0 OR cantidad_retenida>0)) THEN 'ACEPTADA_PARCIAL'
                      ELSE 'ACEPTADA' END WHERE id = p_recepcion;
END $$;

-- CU-04: una llamada SQL es atomica; las filas permanecen bloqueadas hasta commit.
CREATE FUNCTION almacen.confirmar_recepcion(p_recepcion uuid, p_operacion uuid, p_usuario uuid)
RETURNS uuid LANGUAGE plpgsql SET search_path = almacen, pg_temp AS $$
DECLARE v_previa recepcion_confirmacion%ROWTYPE; v_recepcion recepcion%ROWTYPE;
        v_partida record; v_lote uuid; v_caducidad date; v_saldo numeric; v_movimiento bigint;
        v_solicitud jsonb := jsonb_build_object('recepcionId', p_recepcion, 'usuarioId', p_usuario);
BEGIN
    IF p_recepcion IS NULL OR p_operacion IS NULL OR p_usuario IS NULL THEN
        RAISE EXCEPTION 'Datos de confirmacion incompletos' USING ERRCODE = 'P0001';
    END IF;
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
-- Captura completa: encabezado y partidas se guardan en la misma transaccion.
CREATE FUNCTION almacen.registrar_recepcion(p_id uuid, p_folio text, p_proveedor uuid, p_documento text,
    p_orden text, p_entrega uuid, p_usuario uuid, p_partidas jsonb)
RETURNS uuid LANGUAGE plpgsql SET search_path = almacen, pg_temp AS $$
DECLARE v_item jsonb;
BEGIN
    IF p_id IS NULL OR p_usuario IS NULL OR nullif(btrim(p_folio),'') IS NULL OR length(p_folio)>20
       OR p_proveedor IS NULL OR nullif(btrim(p_documento),'') IS NULL OR length(p_documento)>60
       OR (p_orden IS NOT NULL AND length(p_orden)>60)
       OR jsonb_typeof(p_partidas) IS DISTINCT FROM 'array' OR jsonb_array_length(p_partidas)=0 THEN
        RAISE EXCEPTION 'Datos de recepcion incompletos' USING ERRCODE='P0001';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM proveedor WHERE id=p_proveedor AND activo) THEN
        RAISE EXCEPTION 'Proveedor inexistente o inactivo' USING ERRCODE='P0001';
    END IF;
    IF p_entrega IS NOT NULL AND NOT EXISTS (SELECT 1 FROM entrega_prevista WHERE id=p_entrega AND proveedor_id=p_proveedor AND estado IN ('PENDIENTE','PARCIAL')) THEN
        RAISE EXCEPTION 'Entrega prevista no disponible para el proveedor' USING ERRCODE='P0001';
    END IF;
    INSERT INTO recepcion(id,folio,proveedor_id,documento_proveedor,orden_referencia,entrega_prevista_id,recibido_por,origen)
        VALUES(p_id,p_folio,p_proveedor,p_documento,p_orden,p_entrega,p_usuario,'PROVEEDOR')
        ON CONFLICT (folio) DO NOTHING;
    IF NOT FOUND THEN RAISE EXCEPTION 'Folio de recepcion duplicado' USING ERRCODE='P0001'; END IF;
    FOR v_item IN SELECT value FROM jsonb_array_elements(p_partidas) LOOP
        IF (v_item->>'id') IS NULL OR (v_item->>'articuloId') IS NULL OR (v_item->>'recibida') IS NULL
           OR (v_item->>'recibida')::numeric < 0 OR (v_item->>'recibida')::numeric > 9999999999.99
           OR (v_item->>'recibida')::numeric <> round((v_item->>'recibida')::numeric,2)
           OR (v_item->>'condicion') IS NULL OR (v_item->>'condicion') NOT IN ('CORRECTA','DANADA','CADUCIDAD_CORTA','NO_CONFORME','DOCUMENTACION_INCOMPLETA')
           OR NOT EXISTS(SELECT 1 FROM articulo WHERE id=(v_item->>'articuloId')::uuid AND activo)
           OR (p_entrega IS NOT NULL AND NOT EXISTS (SELECT 1 FROM entrega_prevista_detalle WHERE entrega_id=p_entrega AND articulo_id=(v_item->>'articuloId')::uuid)) THEN
            RAISE EXCEPTION 'Partida invalida o no prevista' USING ERRCODE='P0001';
        END IF;
        INSERT INTO recepcion_detalle(id,recepcion_id,articulo_id,lote,caducidad,cantidad_esperada,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id,observaciones,requiere_aceptacion_tecnica,aceptacion_tecnica)
        VALUES((v_item->>'id')::uuid,p_id,(v_item->>'articuloId')::uuid,nullif(v_item->>'lote',''),(v_item->>'caducidad')::date,
            (SELECT cantidad FROM entrega_prevista_detalle WHERE entrega_id=p_entrega AND articulo_id=(v_item->>'articuloId')::uuid),
            (v_item->>'recibida')::numeric,0,v_item->>'condicion',nullif(v_item->>'ubicacionDestinoId','')::uuid,v_item->>'observaciones',
            coalesce((v_item->>'requiereAceptacionTecnica')::boolean,false),
            CASE WHEN coalesce((v_item->>'requiereAceptacionTecnica')::boolean,false) THEN 'PENDIENTE' ELSE 'NO_REQUERIDA' END);
    END LOOP;
    RETURN p_id;
END $$;

-- CU-05: se conserva responsable, fecha, observacion y referencia de evidencia.
CREATE FUNCTION almacen.registrar_dictamen(p_recepcion uuid, p_detalle uuid, p_usuario uuid, p_resultado text, p_observacion text, p_evidencia text)
RETURNS void LANGUAGE plpgsql SET search_path=almacen, pg_temp AS $$
BEGIN
    IF p_usuario IS NULL OR p_resultado IS NULL OR p_resultado NOT IN ('PENDIENTE','ACEPTADA','RECHAZADA')
       OR (p_resultado='ACEPTADA' AND nullif(btrim(p_evidencia),'') IS NULL)
       OR (p_resultado='RECHAZADA' AND nullif(btrim(p_observacion),'') IS NULL) THEN
        RAISE EXCEPTION 'Dictamen incompleto' USING ERRCODE='P0001';
    END IF;
    PERFORM 1 FROM recepcion WHERE id=p_recepcion FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Recepcion inexistente' USING ERRCODE='P0001'; END IF;
    IF EXISTS (SELECT 1 FROM recepcion_confirmacion WHERE recepcion_id=p_recepcion) THEN
        RAISE EXCEPTION 'Recepcion ya confirmada' USING ERRCODE='P0001';
    END IF;
    UPDATE recepcion_detalle SET aceptacion_tecnica=p_resultado,dictamen_observacion=p_observacion,
        dictamen_evidencia=p_evidencia,dictamen_por=p_usuario,dictamen_en=now()
        WHERE id=p_detalle AND recepcion_id=p_recepcion AND requiere_aceptacion_tecnica;
    IF NOT FOUND THEN RAISE EXCEPTION 'Partida inexistente o sin dictamen requerido' USING ERRCODE='P0001'; END IF;
END $$;
REVOKE ALL ON FUNCTION almacen.registrar_recepcion(uuid,text,uuid,text,text,uuid,uuid,jsonb) FROM PUBLIC;
REVOKE ALL ON FUNCTION almacen.registrar_dictamen(uuid,uuid,uuid,text,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.registrar_recepcion(uuid,text,uuid,text,text,uuid,uuid,jsonb), almacen.registrar_dictamen(uuid,uuid,uuid,text,text,text) TO almacen_escritor;

REVOKE ALL ON FUNCTION almacen.validar_recepcion(uuid,uuid,jsonb) FROM PUBLIC;
REVOKE ALL ON FUNCTION almacen.confirmar_recepcion(uuid,uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.validar_recepcion(uuid,uuid,jsonb), almacen.confirmar_recepcion(uuid,uuid,uuid) TO almacen_escritor;

COMMIT;
