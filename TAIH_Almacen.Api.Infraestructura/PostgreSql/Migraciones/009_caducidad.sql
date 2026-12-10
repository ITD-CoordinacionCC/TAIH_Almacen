BEGIN;
-- Una base por unidad. Configurar la politica antes de habilitar el proceso.
CREATE TABLE almacen.politica_caducidad (
    unica boolean PRIMARY KEY DEFAULT true CHECK(unica),
    zona_horaria text NOT NULL,
    dias_aviso integer NOT NULL CHECK(dias_aviso BETWEEN 0 AND 3650),
    ultima_evaluacion timestamptz
);
GRANT SELECT ON almacen.politica_caducidad TO almacen_lector, almacen_escritor;
GRANT UPDATE(ultima_evaluacion) ON almacen.politica_caducidad TO almacen_escritor;
CREATE FUNCTION almacen.validar_zona_caducidad() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NOT EXISTS(SELECT FROM pg_timezone_names WHERE name=NEW.zona_horaria) THEN RAISE EXCEPTION 'Zona horaria desconocida'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER validar_zona BEFORE INSERT OR UPDATE OF zona_horaria ON almacen.politica_caducidad
FOR EACH ROW EXECUTE FUNCTION almacen.validar_zona_caducidad();

CREATE FUNCTION almacen.fecha_operativa() RETURNS date LANGUAGE sql STABLE AS $$
    SELECT (statement_timestamp() AT TIME ZONE zona_horaria)::date FROM almacen.politica_caducidad
$$;
CREATE OR REPLACE VIEW almacen.v_existencia_disponible AS
 SELECT e.*, coalesce(r.total,0) AS reservada, coalesce(c.total,0) AS cuarentena,
 CASE WHEN NOT a.activo OR (u.almacen='CENTRAL' AND (a.controla_caducidad OR l.caducidad IS NOT NULL)
        AND (l.caducidad > (SELECT almacen.fecha_operativa())) IS NOT TRUE)
      OR (u.almacen<>'CENTRAL' AND a.controla_caducidad AND (l.caducidad IS NULL OR l.caducidad<=CURRENT_DATE)) THEN 0
 ELSE greatest(e.cantidad-coalesce(r.total,0)-coalesce(c.total,0),0) END AS disponible
 FROM almacen.existencia e JOIN almacen.articulo a ON a.id=e.articulo_id JOIN almacen.ubicacion u ON u.id=e.ubicacion_id
 LEFT JOIN almacen.lote l ON l.id=e.lote_id
 LEFT JOIN LATERAL (SELECT sum(cantidad) total FROM almacen.reserva_inventario WHERE existencia_id=e.id AND estado='ACTIVA') r ON true
 LEFT JOIN LATERAL (SELECT sum(cantidad) total FROM almacen.cuarentena WHERE existencia_id=e.id AND resuelta_en IS NULL) c ON true;

CREATE FUNCTION almacen.validar_caducidad_surtimiento() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE articulo_uuid uuid; lote_uuid uuid; ubicacion_uuid uuid; vence date; controla boolean;
BEGIN
    IF TG_TABLE_NAME='reserva_inventario' THEN
        IF NEW.estado='LIBERADA' THEN RETURN NEW; END IF;
        SELECT articulo_id,lote_id,ubicacion_id INTO STRICT articulo_uuid,lote_uuid,ubicacion_uuid
          FROM existencia WHERE id=NEW.existencia_id FOR UPDATE;
    ELSE
        IF TG_TABLE_NAME='movimiento' THEN
            IF NEW.tipo NOT IN ('SALIDA','TRASPASO_SALIDA') THEN RETURN NEW; END IF;
        END IF;
        articulo_uuid:=NEW.articulo_id; lote_uuid:=NEW.lote_id; ubicacion_uuid:=NEW.ubicacion_id;
    END IF;
    IF NOT EXISTS(SELECT FROM ubicacion WHERE id=ubicacion_uuid AND almacen='CENTRAL') THEN RETURN NEW; END IF;
    SELECT controla_caducidad INTO STRICT controla FROM articulo WHERE id=articulo_uuid FOR SHARE;
    SELECT caducidad INTO vence FROM lote WHERE id=lote_uuid FOR SHARE;
    IF (controla OR vence IS NOT NULL) AND (vence > fecha_operativa()) IS NOT TRUE THEN
        RAISE EXCEPTION 'Surtimiento bloqueado: lote vencido o fecha no verificable';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER cu11_reserva BEFORE INSERT OR UPDATE ON almacen.reserva_inventario FOR EACH ROW EXECUTE FUNCTION almacen.validar_caducidad_surtimiento();
CREATE TRIGGER cu11_salida BEFORE INSERT OR UPDATE ON almacen.salida_detalle FOR EACH ROW EXECUTE FUNCTION almacen.validar_caducidad_surtimiento();
CREATE TRIGGER cu11_movimiento BEFORE INSERT OR UPDATE ON almacen.movimiento FOR EACH ROW EXECUTE FUNCTION almacen.validar_caducidad_surtimiento();

CREATE FUNCTION almacen.evaluar_caducidades() RETURNS integer LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE hoy date; dias integer; nuevas integer; anterior timestamptz;
BEGIN
    SELECT (statement_timestamp() AT TIME ZONE zona_horaria)::date,dias_aviso,ultima_evaluacion INTO hoy,dias,anterior FROM politica_caducidad FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Configure la politica de caducidad de la unidad'; END IF;
    IF anterior < statement_timestamp()-interval '2 hours' THEN
        INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
          VALUES('CADUCIDAD',gen_random_uuid(),'almacen.caducidad.evaluacion_retrasada',
            jsonb_build_object('ultimaEvaluacion',anterior,'reanudadaEn',statement_timestamp()));
    END IF;
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
      SELECT 'EXISTENCIA',e.id,'almacen.caducidad.fecha_ausente',
          jsonb_build_object('fechaOperativa',hoy,'articuloId',e.articulo_id,'loteId',e.lote_id,'ubicacionId',e.ubicacion_id)
      FROM existencia e JOIN ubicacion u ON u.id=e.ubicacion_id JOIN articulo a ON a.id=e.articulo_id
      LEFT JOIN lote l ON l.id=e.lote_id
      WHERE u.almacen='CENTRAL' AND e.cantidad>0 AND a.controla_caducidad AND l.caducidad IS NULL
        AND NOT EXISTS(SELECT FROM outbox_evento ev WHERE ev.agregado_id=e.id AND ev.tipo_evento='almacen.caducidad.fecha_ausente'
            AND ev.payload->>'fechaOperativa'=hoy::text);
    WITH candidatos AS (
        SELECT DISTINCT e.articulo_id,e.lote_id,l.caducidad,
               CASE WHEN l.caducidad<=hoy THEN 'CADUCADO' ELSE 'PROXIMO_CADUCAR' END tipo
          FROM existencia e JOIN ubicacion u ON u.id=e.ubicacion_id JOIN lote l ON l.id=e.lote_id
          WHERE u.almacen='CENTRAL' AND e.cantidad>0 AND l.caducidad<=hoy+dias
    )
    INSERT INTO alerta_inventario(articulo_id,lote_id,tipo,detalle)
       SELECT c.articulo_id,c.lote_id,c.tipo,'Caducidad: '||c.caducidad FROM candidatos c
       WHERE NOT EXISTS(SELECT FROM alerta_inventario a WHERE a.lote_id=c.lote_id AND a.tipo=c.tipo AND a.atendida_en IS NULL);
    GET DIAGNOSTICS nuevas=ROW_COUNT;
    UPDATE politica_caducidad SET ultima_evaluacion=statement_timestamp();
    RETURN nuevas;
END $$;
REVOKE ALL ON FUNCTION almacen.evaluar_caducidades() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.evaluar_caducidades() TO almacen_escritor;
COMMIT;
