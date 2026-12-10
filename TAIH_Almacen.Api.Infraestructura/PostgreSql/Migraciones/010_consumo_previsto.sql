\connect hsp_almacen
BEGIN;
CREATE TABLE almacen.ficha_consumo (
    id uuid PRIMARY KEY,
    tipo_atencion_id uuid NOT NULL REFERENCES almacen.tipo_atencion(id),
    unidad_atencion text NOT NULL CHECK(unidad_atencion IN ('CONSULTA','PROCEDIMIENTO','EPISODIO','DIA_CAMA')),
    vigente_desde date NOT NULL,
    creada_por uuid NOT NULL,
    creada_en timestamptz NOT NULL DEFAULT now(),
    aprobada_por uuid,
    aprobada_en timestamptz,
    evidencia_clinica text,
    CHECK ((aprobada_por IS NULL)=(aprobada_en IS NULL))
);
CREATE UNIQUE INDEX ux_ficha_vigencia ON almacen.ficha_consumo(tipo_atencion_id,vigente_desde) WHERE aprobada_en IS NOT NULL;
CREATE TABLE almacen.ficha_consumo_insumo (
    ficha_id uuid NOT NULL REFERENCES almacen.ficha_consumo(id),
    articulo_id uuid NOT NULL REFERENCES almacen.articulo(id),
    unidad_base text NOT NULL,
    cantidad numeric(12,4) CHECK(cantidad>0),
    PRIMARY KEY(ficha_id,articulo_id)
);
CREATE VIEW almacen.detalle_ficha_consumo AS
SELECT f.*,t.area_id,p.insumos,p.completa FROM almacen.ficha_consumo f
JOIN almacen.tipo_atencion t ON t.id=f.tipo_atencion_id
CROSS JOIN LATERAL (
    SELECT jsonb_agg(jsonb_build_object('articuloId',i.articulo_id,'unidadBase',i.unidad_base,
        'cantidad',i.cantidad) ORDER BY i.articulo_id) insumos,count(*)>0 AND count(*)=count(i.cantidad) completa
    FROM almacen.ficha_consumo_insumo i WHERE i.ficha_id=f.id
) p;

CREATE FUNCTION almacen.guardar_ficha(p_id uuid,p_tipo uuid,p_unidad text,p_desde date,p_criticos uuid[],p_consumos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE anterior ficha_consumo%ROWTYPE;
BEGIN
    PERFORM 1 FROM tipo_atencion WHERE id=p_tipo FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Tipo de atención inexistente' USING ERRCODE='P0002'; END IF;
    IF coalesce(cardinality(p_criticos),0)=0 OR cardinality(p_criticos)<>(SELECT count(DISTINCT x) FROM unnest(p_criticos) x)
       OR EXISTS(SELECT FROM unnest(p_criticos) x WHERE NOT EXISTS (SELECT FROM articulo WHERE id=x AND activo AND tipo<>'EQUIPO'))
       OR EXISTS(SELECT FROM jsonb_to_recordset(p_consumos) c("articuloId" uuid,cantidad numeric)
            WHERE c."articuloId" IS NULL OR NOT(c."articuloId"=ANY(p_criticos)) OR cantidad IS NULL OR cantidad<=0
                OR cantidad>=100000000 OR cantidad<>round(cantidad,4))
       OR jsonb_array_length(p_consumos)<>(SELECT count(DISTINCT x->>'articuloId') FROM jsonb_array_elements(p_consumos) x)
       THEN RAISE EXCEPTION 'Revisa los insumos críticos y sus cantidades en unidades base' USING ERRCODE='22023'; END IF;
    INSERT INTO ficha_consumo(id,tipo_atencion_id,unidad_atencion,vigente_desde,creada_por)
        VALUES(p_id,p_tipo,p_unidad,p_desde,p_actor) ON CONFLICT(id) DO NOTHING;
    SELECT * INTO STRICT anterior FROM ficha_consumo WHERE id=p_id FOR UPDATE;
    IF anterior.aprobada_en IS NOT NULL OR anterior.tipo_atencion_id<>p_tipo THEN RAISE EXCEPTION 'La versión aprobada o su tipo no se pueden modificar'; END IF;
    UPDATE ficha_consumo SET unidad_atencion=p_unidad,vigente_desde=p_desde WHERE id=p_id;
    DELETE FROM ficha_consumo_insumo WHERE ficha_id=p_id;
    INSERT INTO ficha_consumo_insumo(ficha_id,articulo_id,unidad_base,cantidad)
        SELECT p_id,a.id,a.unidad_medida,c.cantidad FROM articulo a
        LEFT JOIN jsonb_to_recordset(p_consumos) c("articuloId" uuid,cantidad numeric) ON c."articuloId"=a.id
        WHERE a.id=ANY(p_criticos);
    RETURN p_id;
END $$;

CREATE FUNCTION almacen.aprobar_ficha(p_id uuid,p_evidencia text,p_actor uuid) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE ficha ficha_consumo%ROWTYPE;
BEGIN
    PERFORM 1 FROM tipo_atencion WHERE id=(SELECT tipo_atencion_id FROM ficha_consumo WHERE id=p_id) FOR UPDATE;
    SELECT * INTO STRICT ficha FROM ficha_consumo WHERE id=p_id FOR UPDATE;
    IF ficha.aprobada_en IS NOT NULL THEN
        IF ficha.aprobada_por=p_actor AND ficha.evidencia_clinica=p_evidencia THEN RETURN p_id; END IF;
        RAISE EXCEPTION 'La versión ya fue aprobada';
    END IF;
    IF nullif(trim(p_evidencia),'') IS NULL OR NOT (SELECT completa FROM detalle_ficha_consumo WHERE id=p_id)
        OR EXISTS(SELECT FROM ficha_consumo_insumo i JOIN articulo a ON a.id=i.articulo_id
            WHERE i.ficha_id=p_id AND (NOT a.activo OR a.unidad_medida<>i.unidad_base))
        THEN RAISE EXCEPTION 'La ficha necesita consumos completos, unidades vigentes y evidencia clínica'; END IF;
    IF EXISTS(SELECT FROM ficha_consumo WHERE tipo_atencion_id=ficha.tipo_atencion_id AND aprobada_en IS NOT NULL
        AND vigente_desde>=ficha.vigente_desde) THEN RAISE EXCEPTION 'La nueva versión debe iniciar después de la última aprobada'; END IF;
    UPDATE ficha_consumo SET aprobada_por=p_actor,aprobada_en=now(),evidencia_clinica=p_evidencia WHERE id=p_id;
    RETURN p_id;
END $$;

-- La vista anterior sigue atendiendo consumidores que aún usan el catálogo inicial.
CREATE OR REPLACE VIEW almacen.v_capacidad_atencion AS
WITH vigentes AS (
    SELECT DISTINCT ON (tipo_atencion_id) tipo_atencion_id,id FROM almacen.ficha_consumo
    WHERE aprobada_en IS NOT NULL AND vigente_desde<=current_date ORDER BY tipo_atencion_id,vigente_desde DESC
), consumos AS (
    SELECT t.tipo_atencion_id,i.articulo_id,i.cantidad AS cantidad_por_atencion FROM vigentes t
    JOIN almacen.ficha_consumo_insumo i ON i.ficha_id=t.id
    UNION ALL SELECT c.tipo_atencion_id,c.articulo_id,c.cantidad_por_atencion FROM almacen.consumo_previsto c
    WHERE NOT EXISTS (SELECT FROM vigentes t WHERE t.tipo_atencion_id=c.tipo_atencion_id)
)
SELECT c.tipo_atencion_id,min(floor(coalesce(s.total,0)/c.cantidad_por_atencion)) AS capacidad_teorica
FROM consumos c LEFT JOIN (SELECT articulo_id,sum(disponible) total FROM almacen.v_existencia_disponible GROUP BY articulo_id) s
    ON s.articulo_id=c.articulo_id GROUP BY c.tipo_atencion_id;
GRANT SELECT ON almacen.detalle_ficha_consumo TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.guardar_ficha(uuid,uuid,text,date,uuid[],jsonb,uuid),almacen.aprobar_ficha(uuid,text,uuid) FROM PUBLIC;
DO $$ BEGIN IF EXISTS(SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
    GRANT EXECUTE ON FUNCTION almacen.guardar_ficha(uuid,uuid,text,date,uuid[],jsonb,uuid),almacen.aprobar_ficha(uuid,text,uuid) TO almacen_escritor;
END IF; END $$;
COMMIT;
