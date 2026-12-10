\connect hsp_almacen
BEGIN;
ALTER TABLE almacen.registro_contingencia
    ADD COLUMN capturada_en timestamptz,
    ADD COLUMN tipo text CHECK (tipo IN ('RECEPCION','SALIDA')),
    ADD COLUMN folio_digital text,
    ADD COLUMN conciliada_por uuid;
-- Los folios históricos conservan la fecha de captura desconocida.
ALTER TABLE almacen.registro_contingencia ALTER COLUMN capturada_en SET DEFAULT clock_timestamp();
CREATE UNIQUE INDEX ux_contingencia_documento ON almacen.registro_contingencia(tipo,referencia_id)
    WHERE tipo IS NOT NULL AND referencia_id IS NOT NULL;
CREATE TABLE almacen.incidencia_contingencia (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    registro_id uuid NOT NULL REFERENCES almacen.registro_contingencia(id),
    causa text NOT NULL,
    folio_digital text,
    evidencia jsonb NOT NULL,
    reportada_por uuid NOT NULL,
    reportada_en timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE INDEX ix_incidencia_contingencia ON almacen.incidencia_contingencia(registro_id,id);

CREATE VIEW almacen.seguimiento_contingencia AS
SELECT r.*,CASE WHEN regularizado_en IS NOT NULL THEN 'CONCILIADA'
    WHEN EXISTS(SELECT FROM almacen.incidencia_contingencia i WHERE i.registro_id=r.id) THEN 'ESCALADA'
    ELSE 'PENDIENTE' END AS estado,
    coalesce((SELECT jsonb_agg(to_jsonb(i)-'registro_id' ORDER BY i.id)
              FROM almacen.incidencia_contingencia i WHERE i.registro_id=r.id),'[]'::jsonb) AS incidencias
FROM almacen.registro_contingencia r;

-- El expediente es de sólo lectura para el usuario operativo. Las funciones registran cada transición.
CREATE FUNCTION almacen.escalar_contingencia(p_id uuid,p_causa text,p_digital text,p_evidencia jsonb,p_actor uuid)
RETURNS text LANGUAGE plpgsql SET search_path=pg_catalog,almacen,pg_temp AS $$
BEGIN
    -- El llamador mantiene bloqueado el folio físico.
    IF NOT EXISTS (SELECT FROM incidencia_contingencia WHERE registro_id=p_id AND causa=p_causa
            AND folio_digital IS NOT DISTINCT FROM p_digital AND evidencia=p_evidencia) THEN
        INSERT INTO incidencia_contingencia(registro_id,causa,folio_digital,evidencia,reportada_por)
            VALUES(p_id,p_causa,p_digital,p_evidencia,p_actor);
        INSERT INTO bitacora(usuario_id,accion,entidad,entidad_id,folio,folio_relacionado,detalle)
            SELECT p_actor,'CONTINGENCIA_ESCALADA','registro_contingencia',id,folio,p_digital,
                jsonb_build_object('causa',p_causa,'evidencia',p_evidencia) FROM registro_contingencia WHERE id=p_id;
    END IF;
    RETURN p_causa;
END $$;

CREATE FUNCTION almacen.capturar_contingencia(p_folio text,p_tipo text,p_fecha timestamptz,p_datos jsonb,p_actor uuid)
RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE registro registro_contingencia%ROWTYPE;
BEGIN
    IF p_fecha IS NULL OR p_fecha>clock_timestamp() OR p_tipo NOT IN ('RECEPCION','SALIDA') OR
       nullif(trim(p_folio),'') IS NULL OR length(p_folio)>80 OR p_tipo IS NULL OR p_actor IS NULL OR
       jsonb_typeof(p_datos->'partidas') IS DISTINCT FROM 'array' OR jsonb_array_length(p_datos->'partidas')=0 THEN
        RAISE EXCEPTION 'El folio requiere tipo, fecha física válida, responsable y partidas' USING ERRCODE='22023';
    END IF;
    INSERT INTO registro_contingencia(folio,tipo,ocurrido_en,datos,registrado_por)
        VALUES(p_folio,p_tipo,p_fecha,p_datos,p_actor) ON CONFLICT(folio) DO NOTHING RETURNING * INTO registro;
    IF FOUND THEN
        INSERT INTO bitacora(usuario_id,accion,entidad,entidad_id,folio,detalle)
            VALUES(p_actor,'CONTINGENCIA_CAPTURADA','registro_contingencia',registro.id,p_folio,to_jsonb(registro));
        RETURN 'CAPTURADA';
    END IF;
    SELECT * INTO STRICT registro FROM registro_contingencia WHERE folio=p_folio FOR UPDATE;
    IF (registro.tipo,registro.ocurrido_en,registro.datos) IS DISTINCT FROM (p_tipo,p_fecha,p_datos) THEN
        RETURN escalar_contingencia(registro.id,'FOLIO_EN_CONFLICTO',NULL,
            jsonb_build_object('tipo',p_tipo,'fechaFisica',p_fecha,'datos',p_datos),p_actor);
    END IF;
    RETURN 'CAPTURADA';
END $$;

CREATE FUNCTION almacen.conciliar_contingencia(p_folio text,p_digital text,p_actor uuid)
RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE registro registro_contingencia%ROWTYPE; documento uuid; contabilizado jsonb; fisico jsonb;
BEGIN
    SELECT * INTO STRICT registro FROM registro_contingencia WHERE folio=p_folio FOR UPDATE;
    IF registro.regularizado_en IS NOT NULL AND registro.folio_digital=p_digital THEN RETURN 'CONCILIADA'; END IF;
    IF registro.regularizado_en IS NOT NULL OR registro.tipo IS NULL OR registro.referencia_id IS NOT NULL THEN
        RETURN escalar_contingencia(registro.id,'REVISAR_VINCULO_EXISTENTE',p_digital,'{}',p_actor);
    END IF;
    IF registro.tipo='RECEPCION' THEN
        SELECT id INTO documento FROM recepcion WHERE folio=p_digital FOR UPDATE;
    ELSE
        SELECT id INTO documento FROM salida WHERE folio=p_digital FOR UPDATE;
    END IF;
    IF documento IS NULL THEN RETURN 'DOCUMENTO_PENDIENTE'; END IF;
    IF EXISTS (SELECT FROM registro_contingencia WHERE referencia_id=documento AND (tipo=registro.tipo OR tipo IS NULL)) THEN
        RETURN escalar_contingencia(registro.id,'DOCUMENTO_YA_CONCILIADO',p_digital,jsonb_build_object('id',documento),p_actor);
    END IF;

    -- Comparar la existencia física anotada con el saldo inmediatamente posterior a esa operación.
    WITH series AS (
        SELECT a.clave AS articulo,u.clave AS ubicacion,l.lote,sum(m.cantidad) AS cantidad,
            (array_agg(m.saldo_resultante ORDER BY m.id DESC))[1] AS "saldoFinal"
        FROM movimiento m JOIN articulo a ON a.id=m.articulo_id JOIN ubicacion u ON u.id=m.ubicacion_id
        LEFT JOIN lote l ON l.id=m.lote_id WHERE m.referencia_tipo=registro.tipo AND m.referencia_id=documento
          AND ((registro.tipo='RECEPCION' AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA'))
            OR (registro.tipo='SALIDA' AND m.tipo IN ('SALIDA','TRASPASO_SALIDA','MERMA')))
        GROUP BY a.clave,u.clave,l.lote
    )
    SELECT jsonb_agg(to_jsonb(s) ORDER BY articulo,ubicacion,lote) INTO contabilizado FROM series s;
    IF contabilizado IS NULL THEN RETURN 'MOVIMIENTO_PENDIENTE'; END IF;
    SELECT jsonb_agg(f ORDER BY f->>'articulo',f->>'ubicacion',f->>'lote') INTO fisico
        FROM jsonb_array_elements(registro.datos->'partidas') f;
    IF fisico IS DISTINCT FROM contabilizado THEN
        RETURN escalar_contingencia(registro.id,'DIFERENCIA_CON_MOVIMIENTO',p_digital,
            jsonb_build_object('partidasDocumento',contabilizado,'documentoId',documento),p_actor);
    END IF;
    UPDATE registro_contingencia SET regularizado_en=clock_timestamp(),conciliada_por=p_actor,
        referencia_id=documento,folio_digital=p_digital WHERE id=registro.id RETURNING * INTO registro;
    INSERT INTO bitacora(usuario_id,accion,entidad,entidad_id,folio,folio_relacionado,detalle)
        VALUES(p_actor,'CONTINGENCIA_CONCILIADA','registro_contingencia',registro.id,p_folio,p_digital,to_jsonb(registro));
    RETURN 'CONCILIADA';
END $$;
REVOKE ALL ON FUNCTION almacen.escalar_contingencia(uuid,text,text,jsonb,uuid),
    almacen.capturar_contingencia(text,text,timestamptz,jsonb,uuid),almacen.conciliar_contingencia(text,text,uuid) FROM PUBLIC;
GRANT SELECT ON almacen.seguimiento_contingencia TO almacen_lector;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON almacen.registro_contingencia FROM almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.capturar_contingencia(text,text,timestamptz,jsonb,uuid),
            almacen.conciliar_contingencia(text,text,uuid) TO almacen_escritor;
    END IF;
END $$;
COMMIT;
