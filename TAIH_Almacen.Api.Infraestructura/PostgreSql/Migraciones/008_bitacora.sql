\connect hsp_almacen
BEGIN;
ALTER TABLE almacen.bitacora
    ADD COLUMN folio text,
    ADD COLUMN folio_relacionado text,
    ADD COLUMN antecedente_id bigint REFERENCES almacen.bitacora(id),
    ADD COLUMN operacion uuid UNIQUE;
-- Un evento emitido por el sistema no tiene un usuario humano.
ALTER TABLE almacen.bitacora ALTER COLUMN usuario_id DROP NOT NULL;
CREATE INDEX ix_bitacora_folio ON almacen.bitacora(folio,ocurrido_en,id);
CREATE INDEX ix_bitacora_relacion ON almacen.bitacora(folio_relacionado) WHERE folio_relacionado IS NOT NULL;
CREATE INDEX ix_bitacora_actor ON almacen.bitacora(usuario_id,ocurrido_en);
CREATE INDEX ix_bitacora_fecha ON almacen.bitacora(ocurrido_en,id);
-- El responsable del conteo no necesariamente solicitó el ajuste.
ALTER TABLE almacen.conteo_detalle ADD COLUMN ajuste_solicitado_por uuid;

CREATE FUNCTION almacen.capturar_auditoria(tabla text, fila jsonb, anterior jsonb, historica boolean)
RETURNS void LANGUAGE plpgsql SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE
    entidad_uuid uuid;
    documento text := fila->>'folio';
    relacionado text;
    evento record;
    eventos jsonb;
BEGIN
    -- Cada entrada declara acción, atributo que identifica la transición, actor y fecha disponible.
    CASE tabla
    WHEN 'conteo_detalle' THEN
        entidad_uuid := (fila->>'id')::uuid;
        SELECT c.folio INTO documento FROM almacen.conteo_fisico c WHERE c.id=(fila->>'conteo_id')::uuid;
        eventos := '[["AJUSTE_SOLICITADO","ajuste_solicitado_por","ajuste_solicitado_por",null],
                     ["AJUSTE_AUTORIZADO","ajuste_autorizado_por","ajuste_autorizado_por",null]]';
    WHEN 'movimiento' THEN
        entidad_uuid := (fila->>'referencia_id')::uuid;
        CASE fila->>'referencia_tipo'
        WHEN 'RECEPCION' THEN SELECT r.folio,r.orden_referencia INTO documento,relacionado FROM almacen.recepcion r WHERE r.id=entidad_uuid;
        WHEN 'SALDO_INICIAL' THEN SELECT a.folio INTO documento FROM almacen.acta_apertura a WHERE a.id=entidad_uuid;
        WHEN 'CONTEO' THEN SELECT c.folio INTO documento FROM almacen.conteo_fisico c WHERE c.id=entidad_uuid;
        WHEN 'SALIDA' THEN SELECT s.folio INTO documento FROM almacen.salida s WHERE s.id=entidad_uuid;
        ELSE documento := NULL;
        END CASE;
        eventos := '[["MOVIMIENTO_CONFIRMADO","id","usuario_id","ocurrido_en"]]';
    WHEN 'acta_apertura' THEN
        entidad_uuid := (fila->>'id')::uuid;
        eventos := '[["APERTURA_IMPORTADA","id","importado_por","importado_en"],
                     ["APERTURA_CONFIRMADA","confirmado_en","confirmado_por","confirmado_en"]]';
    WHEN 'solicitud_reabasto','respuesta_reabasto' THEN
        entidad_uuid := (fila->>'requisicion_id')::uuid;
        SELECT q.folio INTO documento FROM almacen.requisicion_compra q WHERE q.id=entidad_uuid;
        IF tabla='solicitud_reabasto' THEN
            SELECT fila || jsonb_build_object('actor',q.generada_por,'fecha',q.generada_en) INTO fila
                FROM almacen.requisicion_compra q WHERE q.id=entidad_uuid;
            eventos := '[["REABASTO_SOLICITADO","propuesta_id","actor","fecha"]]';
        ELSE
            eventos := '[["RESPUESTA_REABASTO","operacion","usuario","registrada_en"]]';
        END IF;
    WHEN 'recepcion' THEN
        entidad_uuid := (fila->>'id')::uuid;
        relacionado := fila->>'orden_referencia';
        eventos := '[["RECEPCION_REGISTRADA","id","recibido_por","recibido_en"],
                     ["RECEPCION_VALIDADA","validada_en","validada_por","validada_en"]]';
    WHEN 'recepcion_detalle','recepcion_confirmacion' THEN
        entidad_uuid := (fila->>'recepcion_id')::uuid;
        SELECT r.folio,r.orden_referencia INTO documento,relacionado FROM almacen.recepcion r WHERE r.id=entidad_uuid;
        IF tabla='recepcion_detalle' THEN
            eventos := '[["DICTAMEN_REGISTRADO","dictamen_en","dictamen_por","dictamen_en"]]';
        ELSE
            eventos := '[["RECEPCION_CONFIRMADA","id_operacion","confirmado_por","confirmado_en"]]';
        END IF;
    WHEN 'alerta_operativa' THEN
        entidad_uuid := (fila->>'id')::uuid;
        documento := fila->>'clave_evento';
        eventos := '[["ALERTA_ABIERTA","id","creada_por","creada_en"],["ALERTA_ESCALADA","escalada_en",null,"escalada_en"],
                     ["ALERTA_ACUSADA","acusada_en","responsable","acusada_en"],["ALERTA_RESUELTA","resuelta_en","responsable","resuelta_en"]]';
    WHEN 'outbox_evento' THEN
        entidad_uuid := (fila->>'agregado_id')::uuid;
        IF fila->>'agregado_tipo'='REABASTO' THEN
            SELECT q.folio INTO documento FROM almacen.requisicion_compra q WHERE q.id=entidad_uuid;
        ELSIF fila->>'agregado_tipo'='ALERTA_OPERATIVA' THEN
            SELECT a.clave_evento INTO documento FROM almacen.alerta_operativa a WHERE a.id=entidad_uuid;
        END IF;
        eventos := '[["INTEGRACION_ENCOLADA","id",null,"ocurrido_en"],["INTEGRACION_ENTREGADA","publicado_en",null,"publicado_en"]]';
    ELSE RAISE EXCEPTION 'Fuente de auditoría desconocida';
    END CASE;

    FOR evento IN SELECT e->>0 AS accion,e->>1 AS marca,e->>2 AS actor,e->>3 AS fecha FROM jsonb_array_elements(eventos) e LOOP
        IF fila->>evento.marca IS NOT NULL AND fila->>evento.marca IS DISTINCT FROM anterior->>evento.marca THEN
            INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,folio,folio_relacionado,ocurrido_en,detalle)
                VALUES ((fila->>evento.actor)::uuid,evento.accion,tabla,entidad_uuid,coalesce(documento,entidad_uuid::text),
                    relacionado,coalesce((fila->>evento.fecha)::timestamptz,CASE WHEN NOT historica THEN statement_timestamp() END),
                    jsonb_build_object('datos',fila,'reconstruido',historica));
        END IF;
    END LOOP;
END $$;

CREATE FUNCTION almacen.auditar_operacion() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,almacen,pg_temp AS $$
BEGIN
    PERFORM almacen.capturar_auditoria(TG_TABLE_NAME,to_jsonb(NEW),to_jsonb(OLD),false);
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION almacen.capturar_auditoria(text,jsonb,jsonb,boolean), almacen.auditar_operacion() FROM PUBLIC;

-- Instalar y recuperar antecedentes en la misma transacción. El Compose básico puede carecer de CU-04.
DO $$
DECLARE tabla text;
BEGIN
    FOREACH tabla IN ARRAY ARRAY['conteo_detalle','acta_apertura','solicitud_reabasto','respuesta_reabasto',
        'recepcion','recepcion_detalle','recepcion_confirmacion','movimiento','alerta_operativa','outbox_evento'] LOOP
        IF to_regclass(format('almacen.%I',tabla)) IS NOT NULL THEN
            EXECUTE format('CREATE TRIGGER auditar_cu39 AFTER INSERT OR UPDATE ON almacen.%I
                FOR EACH ROW EXECUTE FUNCTION almacen.auditar_operacion()',tabla);
            EXECUTE format('SELECT almacen.capturar_auditoria(%L,to_jsonb(f),NULL,true) FROM almacen.%I f',tabla,tabla);
        END IF;
    END LOOP;
END $$;

CREATE FUNCTION almacen.reportar_adjunto(p_original bigint,p_operacion uuid,p_referencia text,p_actor uuid)
RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE origen almacen.bitacora%ROWTYPE; previa almacen.bitacora%ROWTYPE; nuevo bigint;
BEGIN
    SELECT * INTO STRICT origen FROM almacen.bitacora WHERE id=p_original;
    IF origen.antecedente_id IS NOT NULL OR nullif(trim(p_referencia),'') IS NULL OR length(p_referencia)>500 OR p_actor IS NULL THEN
        RAISE EXCEPTION 'Se requiere un evento original, una referencia y un responsable';
    END IF;
    INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,folio,folio_relacionado,antecedente_id,operacion,detalle)
        VALUES(p_actor,'ADJUNTO_FALTANTE',origen.entidad,origen.entidad_id,origen.folio,origen.folio_relacionado,
            p_original,p_operacion,jsonb_build_object('referencia',p_referencia))
        ON CONFLICT (operacion) DO NOTHING RETURNING id INTO nuevo;
    IF nuevo IS NOT NULL THEN RETURN nuevo; END IF;
    SELECT * INTO STRICT previa FROM almacen.bitacora WHERE operacion=p_operacion;
    IF (previa.antecedente_id,previa.usuario_id,previa.detalle->>'referencia') IS DISTINCT FROM
       (p_original,p_actor,p_referencia) THEN RAISE EXCEPTION 'Identificador reutilizado con datos distintos'; END IF;
    RETURN previa.id;
END $$;
REVOKE ALL ON FUNCTION almacen.reportar_adjunto(bigint,uuid,text,uuid) FROM PUBLIC;
-- CU-16 conserva el detalle de su decisión dentro de la misma transacción.
UPDATE almacen.bitacora b SET folio=q.folio FROM almacen.requisicion_interna q
    WHERE b.entidad='REQUISICION' AND b.entidad_id=q.id AND b.folio IS NULL;
CREATE FUNCTION almacen.auditar_evaluacion(p_id uuid,p_accion text,p_detalle jsonb) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE solicitud almacen.requisicion_interna%ROWTYPE;
BEGIN
    SELECT * INTO STRICT solicitud FROM almacen.requisicion_interna WHERE id=p_id;
    IF solicitud.autorizado_por IS NULL OR NOT (
        (p_accion='SOLICITUD_AUTORIZADA' AND solicitud.estado='AUTORIZADA') OR
        (p_accion IN ('SOLICITUD_DEVUELTA','SOLICITUD_RECHAZADA') AND solicitud.estado='RECHAZADA')) THEN
        RAISE EXCEPTION 'La decisión no corresponde a la requisición';
    END IF;
    INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle,folio,ocurrido_en)
        VALUES(solicitud.autorizado_por,p_accion,'REQUISICION',p_id,p_detalle,solicitud.folio,solicitud.autorizado_en);
END $$;
REVOKE ALL ON FUNCTION almacen.auditar_evaluacion(uuid,text,jsonb) FROM PUBLIC;
GRANT SELECT ON almacen.bitacora TO almacen_lector;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON almacen.bitacora FROM almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.reportar_adjunto(bigint,uuid,text,uuid) TO almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.auditar_evaluacion(uuid,text,jsonb) TO almacen_escritor;
    END IF;
END $$;
COMMIT;
