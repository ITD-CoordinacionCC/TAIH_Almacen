BEGIN;
ALTER TABLE almacen.requisicion_compra
    ADD COLUMN operacion_reabasto uuid UNIQUE,
    ADD COLUMN escenario_simulado text CHECK (escenario_simulado IN ('TOTAL','PARCIAL','RECHAZO')),
    ADD COLUMN motivo_simulado text,
    ADD COLUMN pedido_original jsonb;
ALTER TABLE almacen.requisicion_compra_detalle
    ADD COLUMN confirmada_simulada numeric(12,2) CHECK (confirmada_simulada BETWEEN 0 AND cantidad_sugerida),
    ADD COLUMN recibida_simulada numeric(12,2) NOT NULL DEFAULT 0 CHECK (recibida_simulada BETWEEN 0 AND confirmada_simulada);

CREATE FUNCTION almacen.enviar_reabasto_materiales(op uuid, actor uuid, escenario text, pedido jsonb)
RETURNS text LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE anterior requisicion_compra%ROWTYPE; solicitud uuid; nuevo_folio text; linea record; evaluacion record; autorizada numeric;
BEGIN
    IF escenario IS NULL OR escenario NOT IN ('TOTAL','PARCIAL','RECHAZO') OR op IS NULL OR actor IS NULL OR
       jsonb_typeof(pedido) IS DISTINCT FROM 'array' OR jsonb_array_length(pedido)=0 THEN
        RAISE EXCEPTION 'La solicitud necesita una operación, un escenario y materiales';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(op::text,0));
    SELECT * INTO anterior FROM requisicion_compra WHERE operacion_reabasto=op;
    IF FOUND THEN
        IF anterior.pedido_original <> pedido OR anterior.generada_por <> actor THEN
            RAISE EXCEPTION 'La operación ya se usó con otros datos';
        END IF;
        RETURN anterior.folio;
    END IF;
    nuevo_folio := 'REA-' || nextval('folio_reabasto');
    WHILE EXISTS(SELECT FROM recepcion WHERE orden_referencia=nuevo_folio)
       OR EXISTS(SELECT FROM requisicion_compra WHERE folio=nuevo_folio) LOOP
        nuevo_folio := 'REA-' || nextval('folio_reabasto');
    END LOOP;
    INSERT INTO requisicion_compra(folio,origen,generada_por,estado,operacion_reabasto,escenario_simulado,motivo_simulado,pedido_original)
    VALUES(nuevo_folio,'PUNTO_REORDEN',actor,CASE WHEN escenario='RECHAZO' THEN 'CANCELADA' ELSE 'ENVIADA_COMPRAS' END,op,escenario,
           CASE escenario WHEN 'TOTAL' THEN 'Disponibilidad completa en la simulación.'
             WHEN 'PARCIAL' THEN 'Disponibilidad limitada en la simulación: hasta la mitad por material.'
             ELSE 'Sin disponibilidad en la simulación.' END,pedido) RETURNING id INTO solicitud;
    FOR linea IN SELECT * FROM jsonb_to_recordset(pedido) AS l(clave text,cantidad numeric) ORDER BY clave LOOP
        SELECT * INTO evaluacion FROM evaluar_desabasto(linea.clave,true);
        IF linea.cantidad IS NULL OR linea.cantidad<=0 OR linea.cantidad<>round(linea.cantidad,2) OR evaluacion.articulo_id IS NULL OR NOT evaluacion.bajo_reorden OR
           linea.cantidad > coalesce(evaluacion.cantidad_sugerida,0) THEN
            RAISE EXCEPTION 'Revisa el faltante actual de %',linea.clave;
        END IF;
        autorizada := CASE escenario WHEN 'TOTAL' THEN linea.cantidad WHEN 'PARCIAL' THEN
            CASE WHEN linea.cantidad=trunc(linea.cantidad) THEN floor(linea.cantidad/2) ELSE trunc(linea.cantidad/2,2) END ELSE 0 END;
        INSERT INTO requisicion_compra_detalle(requisicion_id,articulo_id,cantidad_sugerida,justificacion,confirmada_simulada)
        VALUES(solicitud,evaluacion.articulo_id,linea.cantidad,'Reposición de faltante',autorizada);
    END LOOP;
    RETURN nuevo_folio;
END $$;

CREATE VIEW almacen.seguimiento_materiales AS
SELECT q.folio,q.motivo_simulado AS motivo,
 CASE WHEN sum(d.confirmada_simulada)=0 THEN 'RECHAZADA'
      WHEN sum(d.confirmada_simulada)<sum(d.cantidad_sugerida) THEN 'CONFIRMACION_PARCIAL'
      ELSE 'CONFIRMADA' END AS respuesta,
 CASE WHEN sum(d.confirmada_simulada)=0 THEN 'RECHAZADA'
      WHEN sum(d.recibida_simulada)=sum(d.confirmada_simulada) THEN 'RECIBIDA'
      WHEN sum(d.recibida_simulada)>0 THEN 'RECEPCION_PARCIAL'
      WHEN sum(d.confirmada_simulada)<sum(d.cantidad_sugerida) THEN 'CONFIRMACION_PARCIAL'
      ELSE 'CONFIRMADA' END AS estado,
 jsonb_agg(jsonb_build_object('articuloId',a.id,'clave',a.clave,'nombre',a.nombre,'unidad',a.unidad_medida,
 'solicitada',d.cantidad_sugerida,'confirmada',d.confirmada_simulada,'recibida',d.recibida_simulada,
 'pendiente',d.confirmada_simulada-d.recibida_simulada) ORDER BY a.clave) AS partidas
FROM almacen.requisicion_compra q JOIN almacen.requisicion_compra_detalle d ON d.requisicion_id=q.id
JOIN almacen.articulo a ON a.id=d.articulo_id WHERE q.operacion_reabasto IS NOT NULL GROUP BY q.id;

CREATE FUNCTION almacen.validar_entrada_material() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE solicitud uuid;
BEGIN
    SELECT q.id INTO solicitud FROM recepcion r JOIN requisicion_compra q ON q.folio=r.orden_referencia
    WHERE r.id=NEW.referencia_id AND q.operacion_reabasto IS NOT NULL FOR UPDATE OF q;
    IF NOT FOUND THEN RETURN NEW; END IF;
    UPDATE requisicion_compra_detalle SET recibida_simulada=recibida_simulada+NEW.cantidad
    WHERE requisicion_id=solicitud AND articulo_id=NEW.articulo_id AND NEW.cantidad>0
      AND recibida_simulada+NEW.cantidad<=confirmada_simulada;
    IF NOT FOUND THEN RAISE EXCEPTION 'La entrada supera la cantidad autorizada pendiente para el material'; END IF;
    IF NOT EXISTS(SELECT FROM requisicion_compra_detalle WHERE requisicion_id=solicitud AND recibida_simulada<confirmada_simulada) THEN
        UPDATE requisicion_compra SET estado='ATENDIDA' WHERE id=solicitud;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER controlar_entrada_material AFTER INSERT ON almacen.movimiento FOR EACH ROW
 WHEN (NEW.referencia_tipo='RECEPCION' AND NEW.tipo IN ('ENTRADA','TRASPASO_ENTRADA'))
 EXECUTE FUNCTION almacen.validar_entrada_material();
REVOKE ALL ON FUNCTION almacen.enviar_reabasto_materiales(uuid,uuid,text,jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.enviar_reabasto_materiales(uuid,uuid,text,jsonb) TO almacen_escritor;
GRANT SELECT ON almacen.seguimiento_materiales TO almacen_lector;
COMMIT;
