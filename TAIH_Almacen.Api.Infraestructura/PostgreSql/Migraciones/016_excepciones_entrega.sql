BEGIN;
CREATE TABLE almacen.excepcion_entrega (
 id uuid PRIMARY KEY,
 referencia varchar(60) NOT NULL,
 tipo text NOT NULL CHECK (tipo IN ('REFERENCIA_INEXISTENTE','REFERENCIA_DUPLICADA','ORIGEN_NO_ACLARADO')),
 motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 2000),
 datos jsonb NOT NULL,
 estado text NOT NULL DEFAULT 'ABIERTA' CHECK (estado IN ('ABIERTA','ACLARADA')),
 registrada_por uuid,
 registrada_en timestamptz NOT NULL DEFAULT now(),
 aclaracion jsonb,
 entrega_correcta_id uuid REFERENCES almacen.entrega_prevista(id),
 aclarada_por uuid,
 aclarada_en timestamptz,
 CHECK ((estado='ABIERTA' AND aclaracion IS NULL AND entrega_correcta_id IS NULL AND aclarada_por IS NULL AND aclarada_en IS NULL)
     OR (estado='ACLARADA' AND aclaracion IS NOT NULL AND entrega_correcta_id IS NOT NULL AND aclarada_por IS NOT NULL AND aclarada_en IS NOT NULL))
);
CREATE INDEX excepcion_entrega_abierta ON almacen.excepcion_entrega(referencia) WHERE estado='ABIERTA';

-- El folio canonico y su cantidad prevista no se sobrescriben al detectar diferencias.
CREATE FUNCTION almacen.registrar_excepcion_entrega(p_id uuid,p_referencia text,p_tipo text,p_motivo text,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE anterior excepcion_entrega; encontrada uuid;
BEGIN
 IF p_id IS NULL OR p_id='00000000-0000-0000-0000-000000000000'::uuid OR coalesce(length(btrim(p_referencia)),0) NOT BETWEEN 1 AND 60
    OR p_tipo IS NULL OR p_tipo NOT IN ('REFERENCIA_INEXISTENTE','REFERENCIA_DUPLICADA','ORIGEN_NO_ACLARADO')
    OR coalesce(length(btrim(p_motivo)),0) NOT BETWEEN 1 AND 2000 OR p_datos IS NULL THEN
   RAISE EXCEPTION 'Revise referencia, tipo, motivo y datos de la excepcion';
 END IF;
 PERFORM pg_advisory_xact_lock(hashtextextended('entrega-excepcion:'||p_referencia,0));
 -- Mismo bloqueo que confirmar_recepcion: una incidencia y una entrada no se cruzan.
 PERFORM id FROM entrega_prevista WHERE referencia=p_referencia FOR UPDATE;
 SELECT * INTO anterior FROM excepcion_entrega WHERE id=p_id;
 IF FOUND THEN
   IF anterior.referencia<>p_referencia OR anterior.tipo<>p_tipo OR anterior.motivo<>p_motivo
      OR anterior.datos<>p_datos OR anterior.registrada_por IS DISTINCT FROM p_actor THEN
     RAISE EXCEPTION 'El identificador de excepcion ya existe con datos diferentes';
   END IF;
   RETURN anterior.id;
 END IF;
 SELECT id INTO encontrada FROM excepcion_entrega
 WHERE referencia=p_referencia AND tipo=p_tipo AND motivo=p_motivo AND datos=p_datos
   AND registrada_por IS NOT DISTINCT FROM p_actor AND estado='ABIERTA' ORDER BY registrada_en LIMIT 1;
 IF FOUND THEN RETURN encontrada; END IF;
 INSERT INTO excepcion_entrega(id,referencia,tipo,motivo,datos,registrada_por)
 VALUES(p_id,p_referencia,p_tipo,p_motivo,p_datos,p_actor);
 RETURN p_id;
END $$;

CREATE FUNCTION almacen.aclarar_excepcion_entrega(p_id uuid,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE anterior excepcion_entrega; entrega uuid;
BEGIN
 IF p_actor IS NULL OR p_actor='00000000-0000-0000-0000-000000000000'::uuid
 OR coalesce(length(btrim(p_datos->>'referenciaCorrecta')),0) NOT BETWEEN 1 AND 60
 OR coalesce(length(btrim(p_datos->>'motivo')),0) NOT BETWEEN 1 AND 2000
 OR coalesce(length(btrim(p_datos->>'evidencia')),0) NOT BETWEEN 1 AND 2000 THEN
   RAISE EXCEPTION 'Indique responsable, referencia correcta, motivo y evidencia de la aclaracion';
 END IF;
 SELECT * INTO anterior FROM excepcion_entrega WHERE id=p_id FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Excepcion inexistente'; END IF;
 IF anterior.estado='ACLARADA' THEN
   IF anterior.aclaracion<>p_datos OR anterior.aclarada_por<>p_actor THEN
     RAISE EXCEPTION 'La excepcion ya se aclaro con otros datos';
   END IF;
   RETURN anterior.id;
 END IF;
 SELECT id INTO entrega FROM entrega_prevista WHERE referencia=p_datos->>'referenciaCorrecta';
 IF NOT FOUND THEN RAISE EXCEPTION 'La referencia correcta debe estar registrada antes de aclarar'; END IF;
 UPDATE excepcion_entrega SET estado='ACLARADA',aclaracion=p_datos,entrega_correcta_id=entrega,
   aclarada_por=p_actor,aclarada_en=now() WHERE id=p_id;
 RETURN p_id;
END $$;

CREATE FUNCTION almacen.validar_excepciones_entrega_confirmacion()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
BEGIN
 IF EXISTS(SELECT FROM recepcion r JOIN entrega_prevista ep ON ep.id=r.entrega_prevista_id
   JOIN excepcion_entrega ee ON ee.referencia=ep.referencia
   WHERE r.id=NEW.recepcion_id AND ee.estado='ABIERTA') THEN
   RAISE EXCEPTION 'La entrega prevista tiene una excepcion pendiente de aclaracion';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER excepciones_entrega_confirmar BEFORE INSERT ON almacen.recepcion_confirmacion
FOR EACH ROW EXECUTE FUNCTION almacen.validar_excepciones_entrega_confirmacion();
REVOKE ALL ON FUNCTION almacen.registrar_excepcion_entrega(uuid,text,text,text,jsonb,uuid),
 almacen.aclarar_excepcion_entrega(uuid,jsonb,uuid),almacen.validar_excepciones_entrega_confirmacion() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.registrar_excepcion_entrega(uuid,text,text,text,jsonb,uuid),
 almacen.aclarar_excepcion_entrega(uuid,jsonb,uuid) TO almacen_escritor;
GRANT SELECT ON almacen.excepcion_entrega TO almacen_escritor,almacen_lector;
REVOKE INSERT,UPDATE,DELETE ON almacen.excepcion_entrega FROM almacen_escritor;
COMMIT;
