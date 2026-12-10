\connect hsp_almacen
BEGIN;

CREATE SEQUENCE almacen.folio_reabasto MAXVALUE 9999999999999999;
CREATE TABLE almacen.solicitud_reabasto (
    requisicion_id uuid PRIMARY KEY REFERENCES almacen.requisicion_compra(id),
    propuesta_id uuid NOT NULL UNIQUE REFERENCES almacen.propuesta_reposicion(alerta_id),
    respaldo jsonb NOT NULL,
    canal text NOT NULL,
    limite_respuesta timestamptz NOT NULL
);
CREATE TABLE almacen.respuesta_reabasto (
    numero bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    requisicion_id uuid NOT NULL REFERENCES almacen.solicitud_reabasto(requisicion_id),
    operacion uuid NOT NULL,
    tipo text NOT NULL CHECK (tipo IN ('CONFIRMADA','RECHAZADA','SIN_RESPUESTA','CANCELADA')),
    referencia text,
    confirmada numeric(12,2),
    motivo text,
    usuario uuid NOT NULL,
    registrada_en timestamptz NOT NULL DEFAULT now(),
    UNIQUE (requisicion_id, operacion)
);
CREATE INDEX ix_recepcion_orden_reabasto ON almacen.recepcion(orden_referencia) WHERE orden_referencia IS NOT NULL;

-- CU-04 registra el folio de la solicitud en orden_referencia. Sólo acredita entradas físicas del artículo solicitado.
CREATE VIEW almacen.entrada_reabasto AS
SELECT q.id AS requisicion_id,r.folio,sum(m.cantidad) AS cantidad
FROM almacen.solicitud_reabasto s
JOIN almacen.requisicion_compra q ON q.id=s.requisicion_id
JOIN almacen.requisicion_compra_detalle d ON d.requisicion_id=q.id
JOIN almacen.recepcion r ON r.orden_referencia=q.folio
JOIN almacen.movimiento m ON m.referencia_id=r.id AND m.referencia_tipo='RECEPCION'
    AND m.articulo_id=d.articulo_id AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA')
GROUP BY q.id,r.folio;

CREATE VIEW almacen.seguimiento_reabasto AS
SELECT q.folio,s.propuesta_id,s.canal,s.limite_respuesta,s.respaldo,d.cantidad_sugerida AS solicitada,
    coalesce(u.confirmada,0) AS confirmada,e.recibida,greatest(d.cantidad_sugerida-e.recibida,0) AS pendiente,
    CASE WHEN q.estado='CANCELADA' THEN 'CANCELADA'
         WHEN e.recibida>=d.cantidad_sugerida THEN 'RECIBIDA'
         WHEN e.recibida>0 THEN 'RECEPCION_PARCIAL'
         WHEN u.tipo='CONFIRMADA' AND u.confirmada<d.cantidad_sugerida THEN 'CONFIRMACION_PARCIAL'
         ELSE coalesce(u.tipo,'SOLICITADA') END AS estado,
    e.entradas,q.generada_por,q.generada_en,
    coalesce((SELECT jsonb_agg(to_jsonb(h)-'requisicion_id' ORDER BY h.numero)
              FROM almacen.respuesta_reabasto h WHERE h.requisicion_id=q.id),'[]'::jsonb) AS historial
FROM almacen.solicitud_reabasto s JOIN almacen.requisicion_compra q ON q.id=s.requisicion_id
JOIN almacen.requisicion_compra_detalle d ON d.requisicion_id=q.id
LEFT JOIN LATERAL (SELECT tipo,confirmada FROM almacen.respuesta_reabasto
    WHERE requisicion_id=q.id ORDER BY numero DESC LIMIT 1) u ON true
CROSS JOIN LATERAL (SELECT coalesce(sum(x.cantidad),0) AS recibida,
    coalesce(jsonb_agg(jsonb_build_object('folio',x.folio,'cantidad',x.cantidad) ORDER BY x.folio),'[]'::jsonb) AS entradas
    FROM almacen.entrada_reabasto x WHERE x.requisicion_id=q.id) e;

CREATE FUNCTION almacen.solicitar_reabasto(p_propuesta uuid,p_canal text,p_limite timestamptz,p_usuario uuid)
RETURNS text LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE propuesta propuesta_reposicion%ROWTYPE; anterior record; pedido requisicion_compra%ROWTYPE; cantidad numeric;
BEGIN
    SELECT * INTO STRICT propuesta FROM propuesta_reposicion WHERE alerta_id=p_propuesta FOR UPDATE;
    SELECT q.folio,s.canal,s.limite_respuesta INTO anterior FROM solicitud_reabasto s
        JOIN requisicion_compra q ON q.id=s.requisicion_id WHERE s.propuesta_id=p_propuesta;
    IF FOUND THEN
        IF anterior.canal IS DISTINCT FROM p_canal OR anterior.limite_respuesta IS DISTINCT FROM p_limite THEN
            RAISE EXCEPTION 'La propuesta ya tiene una solicitud con otros datos';
        END IF;
        RETURN anterior.folio;
    END IF;
    cantidad := (propuesta.evaluacion->>'cantidad_sugerida')::numeric;
    IF propuesta.cerrada_en IS NOT NULL OR coalesce(cantidad,0)<=0 OR cantidad>9999999999.99 THEN
        RAISE EXCEPTION 'La propuesta debe estar abierta y tener una cantidad válida';
    END IF;
    IF nullif(trim(p_canal),'') IS NULL OR length(p_canal)>80 OR p_limite IS NULL OR p_limite<=now() THEN
        RAISE EXCEPTION 'Indica el canal y un plazo de respuesta futuro';
    END IF;
    LOOP
        pedido.folio := 'REA-'||nextval('folio_reabasto');
        IF EXISTS (SELECT FROM recepcion WHERE orden_referencia=pedido.folio) THEN CONTINUE; END IF;
        INSERT INTO requisicion_compra(folio,origen,generada_por,estado)
            VALUES(pedido.folio,'PUNTO_REORDEN',p_usuario,'ENVIADA_COMPRAS')
            ON CONFLICT (folio) DO NOTHING RETURNING * INTO pedido;
        EXIT WHEN FOUND;
    END LOOP;
    INSERT INTO requisicion_compra_detalle(requisicion_id,articulo_id,cantidad_sugerida,justificacion)
        VALUES(pedido.id,propuesta.articulo_id,cantidad,'Propuesta CU-33 validada por Almacén');
    INSERT INTO solicitud_reabasto(requisicion_id,propuesta_id,respaldo,canal,limite_respuesta)
        VALUES(pedido.id,p_propuesta,propuesta.evaluacion,p_canal,p_limite);
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
        VALUES('REABASTO',pedido.id,'ReabastoSolicitado',jsonb_build_object('folio',pedido.folio,'propuestaId',p_propuesta,
            'canal',p_canal,'limiteRespuesta',p_limite,'usuario',p_usuario,'cantidad',cantidad,'respaldo',propuesta.evaluacion));
    RETURN pedido.folio;
END $$;

CREATE FUNCTION almacen.responder_reabasto(p_folio text,p_operacion uuid,p_tipo text,p_referencia text,
    p_cantidad numeric,p_motivo text,p_usuario uuid)
RETURNS text LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE pedido record; previa respuesta_reabasto%ROWTYPE; recibida numeric; faltante numeric;
BEGIN
    SELECT q.id,q.estado,s.limite_respuesta,d.cantidad_sugerida INTO STRICT pedido FROM solicitud_reabasto s
        JOIN requisicion_compra q ON q.id=s.requisicion_id JOIN requisicion_compra_detalle d ON d.requisicion_id=q.id
        WHERE q.folio=p_folio FOR UPDATE OF q;
    SELECT * INTO previa FROM respuesta_reabasto WHERE requisicion_id=pedido.id AND operacion=p_operacion;
    IF FOUND THEN
        IF (previa.tipo,previa.referencia,previa.confirmada,previa.motivo) IS DISTINCT FROM
            (p_tipo,p_referencia,p_cantidad,p_motivo) THEN RAISE EXCEPTION 'La operación ya se registró con otros datos'; END IF;
        RETURN p_folio;
    END IF;
    SELECT coalesce(sum(cantidad),0) INTO recibida FROM entrada_reabasto WHERE requisicion_id=pedido.id;
    IF pedido.estado='CANCELADA' OR recibida>=pedido.cantidad_sugerida THEN RAISE EXCEPTION 'La solicitud está cerrada'; END IF;
    IF p_tipo NOT IN ('CONFIRMADA','RECHAZADA','SIN_RESPUESTA','CANCELADA') OR p_tipo IS NULL
        OR (p_tipo IN ('CONFIRMADA','RECHAZADA') AND nullif(trim(p_referencia),'') IS NULL)
        OR (p_tipo<>'CONFIRMADA' AND (nullif(trim(p_motivo),'') IS NULL OR p_cantidad IS NOT NULL))
        OR (p_tipo='CONFIRMADA' AND (p_cantidad IS NULL OR p_cantidad<=0 OR p_cantidad<recibida
            OR p_cantidad>pedido.cantidad_sugerida OR p_cantidad<>round(p_cantidad,2))) THEN
        RAISE EXCEPTION 'Respuesta, referencia, motivo o cantidad inválidos';
    END IF;
    IF p_tipo='SIN_RESPUESTA' AND (now()<pedido.limite_respuesta OR
        EXISTS (SELECT FROM respuesta_reabasto WHERE requisicion_id=pedido.id)) THEN
        RAISE EXCEPTION 'Se requiere un plazo vencido sin respuesta previa';
    END IF;
    INSERT INTO respuesta_reabasto(requisicion_id,operacion,tipo,referencia,confirmada,motivo,usuario)
        VALUES(pedido.id,p_operacion,p_tipo,p_referencia,p_cantidad,p_motivo,p_usuario);
    IF p_tipo='CANCELADA' THEN UPDATE requisicion_compra SET estado='CANCELADA' WHERE id=pedido.id; END IF;
    faltante:=pedido.cantidad_sugerida-greatest(recibida,coalesce(p_cantidad,0));
    IF p_tipo<>'CANCELADA' AND faltante>0 THEN
        INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,correlation_id,payload)
            VALUES('REABASTO',pedido.id,'FaltanteReabastoEscalado',p_operacion,jsonb_build_object(
                'folio',p_folio,'faltante',faltante,'tipo',p_tipo,'referencia',p_referencia,'motivo',p_motivo));
    END IF;
    RETURN p_folio;
END $$;

-- Mantener el estado del encabezado compartido al confirmar la última entrada, en la transacción de CU-04.
CREATE FUNCTION almacen.actualizar_reabasto_recibido() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE pedido record;
BEGIN
    SELECT q.id,d.cantidad_sugerida INTO pedido FROM recepcion r JOIN requisicion_compra q ON q.folio=r.orden_referencia
        JOIN solicitud_reabasto s ON s.requisicion_id=q.id JOIN requisicion_compra_detalle d ON d.requisicion_id=q.id
        WHERE r.id=NEW.referencia_id AND d.articulo_id=NEW.articulo_id AND q.estado='ENVIADA_COMPRAS' FOR UPDATE OF q;
    IF FOUND AND (SELECT sum(cantidad) FROM entrada_reabasto WHERE requisicion_id=pedido.id)>=pedido.cantidad_sugerida THEN
        UPDATE requisicion_compra SET estado='ATENDIDA' WHERE id=pedido.id;
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER movimiento_reabasto AFTER INSERT ON almacen.movimiento FOR EACH ROW
    WHEN (NEW.referencia_tipo='RECEPCION' AND NEW.tipo IN ('ENTRADA','TRASPASO_ENTRADA'))
    EXECUTE FUNCTION almacen.actualizar_reabasto_recibido();

GRANT SELECT ON almacen.seguimiento_reabasto TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.solicitar_reabasto(uuid,text,timestamptz,uuid),
    almacen.responder_reabasto(text,uuid,text,text,numeric,text,uuid) FROM PUBLIC;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        GRANT SELECT,INSERT ON almacen.solicitud_reabasto,almacen.respuesta_reabasto TO almacen_escritor;
        GRANT SELECT ON almacen.entrada_reabasto TO almacen_escritor;
        GRANT USAGE ON SEQUENCE almacen.folio_reabasto,almacen.respuesta_reabasto_numero_seq TO almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.solicitar_reabasto(uuid,text,timestamptz,uuid),
            almacen.responder_reabasto(text,uuid,text,text,numeric,text,uuid) TO almacen_escritor;
    END IF;
END $$;
COMMIT;
