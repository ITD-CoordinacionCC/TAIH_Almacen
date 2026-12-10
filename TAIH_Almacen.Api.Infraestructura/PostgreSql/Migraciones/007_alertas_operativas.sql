\connect hsp_almacen
BEGIN;
CREATE TABLE almacen.alerta_operativa (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tipo text NOT NULL CHECK(tipo IN ('VENCIMIENTO','DESABASTO','RESGUARDO','INTEGRACION')),
    clave_evento text NOT NULL CHECK(length(trim(clave_evento)) BETWEEN 1 AND 160),
    ambito text NOT NULL CHECK(length(trim(ambito)) BETWEEN 1 AND 200),
    responsable uuid NOT NULL,
    creada_por uuid NOT NULL,
    creada_en timestamptz NOT NULL DEFAULT now(),
    escalar_en timestamptz,
    escalada_en timestamptz,
    acusada_en timestamptz,
    resuelta_en timestamptz,
    resolucion text
);
CREATE UNIQUE INDEX ux_alerta_operativa_abierta ON almacen.alerta_operativa(tipo,clave_evento) WHERE resuelta_en IS NULL;
CREATE INDEX ix_alerta_operativa_plazo ON almacen.alerta_operativa(escalar_en) WHERE escalada_en IS NULL AND resuelta_en IS NULL;
ALTER TABLE almacen.outbox_evento ADD COLUMN siguiente_intento timestamptz;
CREATE INDEX ix_outbox_alerta_operativa ON almacen.outbox_evento(siguiente_intento,ocurrido_en)
    WHERE agregado_tipo='ALERTA_OPERATIVA' AND publicado_en IS NULL;

CREATE FUNCTION almacen.abrir_alerta(p_tipo text,p_clave text,p_ambito text,p_responsable uuid,p_actor uuid,p_escalar timestamptz)
RETURNS uuid LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE alerta alerta_operativa%ROWTYPE;
BEGIN
    INSERT INTO alerta_operativa(tipo,clave_evento,ambito,responsable,creada_por,escalar_en)
        VALUES(p_tipo,p_clave,p_ambito,p_responsable,p_actor,p_escalar)
        ON CONFLICT(tipo,clave_evento) WHERE resuelta_en IS NULL DO UPDATE
        SET escalar_en=least(alerta_operativa.escalar_en,excluded.escalar_en)
        RETURNING * INTO alerta;
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
        VALUES('ALERTA_OPERATIVA',alerta.id,'AlertaAbierta',to_jsonb(alerta)) ON CONFLICT DO NOTHING;
    RETURN alerta.id;
END $$;
CREATE UNIQUE INDEX ux_aviso_alerta ON almacen.outbox_evento(agregado_id,tipo_evento) WHERE agregado_tipo='ALERTA_OPERATIVA';

CREATE FUNCTION almacen.atender_alerta(p_id uuid,p_actor uuid,p_resolucion text)
RETURNS void LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE alerta alerta_operativa%ROWTYPE;
BEGIN
    SELECT * INTO STRICT alerta FROM alerta_operativa WHERE id=p_id FOR UPDATE;
    IF alerta.responsable<>p_actor THEN RAISE EXCEPTION 'Se requiere el responsable asignado' USING ERRCODE='42501'; END IF;
    IF p_resolucion IS NULL THEN
        UPDATE alerta_operativa SET acusada_en=now() WHERE id=p_id AND acusada_en IS NULL;
    ELSIF alerta.acusada_en IS NULL THEN RAISE EXCEPTION 'Registra primero el acuse';
    ELSIF alerta.resuelta_en IS NOT NULL AND alerta.resolucion<>p_resolucion THEN RAISE EXCEPTION 'La resolución ya está registrada';
    ELSE
        UPDATE alerta_operativa SET resuelta_en=now(), resolucion=p_resolucion WHERE id=p_id AND resuelta_en IS NULL;
    END IF;
END $$;

CREATE FUNCTION almacen.escalar_alertas() RETURNS void LANGUAGE sql SET search_path=almacen,pg_temp AS $$
    WITH pendientes AS (
        UPDATE alerta_operativa SET escalada_en=now() WHERE escalar_en<=now() AND escalada_en IS NULL AND resuelta_en IS NULL
        RETURNING *
    )
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
        SELECT 'ALERTA_OPERATIVA',id,'AlertaCriticaEscalada',to_jsonb(pendientes) FROM pendientes
$$;

-- Cada ficha CU-33 identifica una incidencia y al operador que inició su seguimiento.
CREATE FUNCTION almacen.publicar_desabasto_operativo() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
BEGIN
    PERFORM abrir_alerta('DESABASTO',NEW.alerta_id::text,NEW.evaluacion->>'clave',NEW.evaluada_por,NEW.evaluada_por,NULL);
    RETURN NULL;
END $$;
CREATE TRIGGER propuesta_alerta_operativa AFTER INSERT ON almacen.propuesta_reposicion FOR EACH ROW
    EXECUTE FUNCTION almacen.publicar_desabasto_operativo();
SELECT almacen.abrir_alerta('DESABASTO',alerta_id::text,evaluacion->>'clave',evaluada_por,evaluada_por,NULL)
    FROM almacen.propuesta_reposicion WHERE cerrada_en IS NULL;

CREATE VIEW almacen.seguimiento_alerta AS
SELECT a.*,coalesce((SELECT jsonb_agg(jsonb_build_object('evento',o.tipo_evento,'intentos',o.intentos,
    'ultimoError',o.ultimo_error,'publicadoEn',o.publicado_en,'siguienteIntento',o.siguiente_intento) ORDER BY o.ocurrido_en)
    FROM almacen.outbox_evento o WHERE o.agregado_tipo='ALERTA_OPERATIVA' AND o.agregado_id=a.id),'[]'::jsonb) AS avisos
FROM almacen.alerta_operativa a;
GRANT SELECT ON almacen.seguimiento_alerta TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.abrir_alerta(text,text,text,uuid,uuid,timestamptz),almacen.atender_alerta(uuid,uuid,text),
    almacen.escalar_alertas() FROM PUBLIC;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        GRANT SELECT,INSERT,UPDATE ON almacen.alerta_operativa TO almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.abrir_alerta(text,text,text,uuid,uuid,timestamptz),almacen.atender_alerta(uuid,uuid,text),
            almacen.escalar_alertas() TO almacen_escritor;
    END IF;
END $$;
COMMIT;
