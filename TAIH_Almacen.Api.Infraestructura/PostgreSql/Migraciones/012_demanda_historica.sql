\connect hsp_almacen
BEGIN;
CREATE TABLE almacen.corte_demanda (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tipo_atencion_id uuid NOT NULL REFERENCES almacen.tipo_atencion(id),
    desde date NOT NULL, hasta date NOT NULL CHECK(hasta>=desde),
    version integer NOT NULL CHECK(version>=0),
    datos jsonb NOT NULL,
    importado_por uuid, importado_en timestamptz,
    publicado_por uuid, publicado_en timestamptz,
    vigente boolean NOT NULL DEFAULT false,
    ficha_id uuid REFERENCES almacen.ficha_consumo(id),
    UNIQUE(tipo_atencion_id,desde,hasta,version)
);
CREATE UNIQUE INDEX ux_corte_demanda_vigente ON almacen.corte_demanda(tipo_atencion_id,desde,hasta) WHERE vigente;
CREATE TABLE almacen.consumo_atribuido (
    corte_id uuid NOT NULL REFERENCES almacen.corte_demanda(id),
    id_evento uuid NOT NULL REFERENCES almacen.consumo_reportado(id_evento),
    grupo text NOT NULL, articulo_id uuid NOT NULL REFERENCES almacen.articulo(id),
    unidad_base text NOT NULL, cantidad numeric(12,2) NOT NULL,
    PRIMARY KEY(corte_id,id_evento)
);
CREATE INDEX ix_consumo_atribuido_evento ON almacen.consumo_atribuido(id_evento);

-- Conservar los datos previos sin inferir el total declarado, una definición o un actor.
INSERT INTO almacen.corte_demanda(tipo_atencion_id,desde,hasta,version,vigente,datos)
SELECT tipo_atencion_id,desde,hasta,0,true,jsonb_build_object('origen',string_agg(DISTINCT origen,', ' ORDER BY origen),
    'antecedentes',jsonb_agg(to_jsonb(d) ORDER BY grupo),
    'derechohabientes',max(cantidad) FILTER(WHERE grupo='DERECHOHABIENTE'),
    'noDerechohabientes',max(cantidad) FILTER(WHERE grupo='NO_DERECHOHABIENTE'),
    'pendientes',max(cantidad) FILTER(WHERE grupo='PENDIENTE'))
FROM almacen.demanda_atencion d GROUP BY tipo_atencion_id,desde,hasta;

CREATE FUNCTION almacen.importar_demanda(p_tipo uuid,p_desde date,p_hasta date,p_version integer,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE corte corte_demanda%ROWTYPE;
    total bigint:=(p_datos->>'totalInformado')::bigint;
    d bigint:=(p_datos->>'derechohabientes')::bigint;
    n bigint:=(p_datos->>'noDerechohabientes')::bigint;
    p bigint:=(p_datos->>'pendientes')::bigint;
    suma bigint:=coalesce(d,0)+coalesce(n,0)+coalesce(p,0);
BEGIN
    PERFORM 1 FROM tipo_atencion WHERE id=p_tipo FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Tipo de atención inexistente' USING ERRCODE='P0002'; END IF;
    IF p_datos->>'unidad' IS NULL OR p_datos->>'unidad' NOT IN ('CONSULTA','PROCEDIMIENTO','EGRESO','EPISODIO','DIA_CAMA')
        OR nullif(trim(p_datos->>'origen'),'') IS NULL OR nullif(trim(p_datos->>'definicion'),'') IS NULL
        OR NOT EXISTS(SELECT FROM pg_timezone_names WHERE name=p_datos->>'zonaHoraria')
        OR jsonb_typeof(p_datos->'vinculos') IS DISTINCT FROM 'array' THEN
        RAISE EXCEPTION 'Faltan metadatos válidos de la fuente o sus vínculos' USING ERRCODE='22023';
    END IF;
    IF EXISTS(SELECT FROM jsonb_array_elements(p_datos->'vinculos') e WHERE e->>'grupo' IS NULL
        OR e->>'grupo' NOT IN ('DERECHOHABIENTE','NO_DERECHOHABIENTE','PENDIENTE'))
        OR jsonb_array_length(p_datos->'vinculos')<>(SELECT count(DISTINCT e->>'eventoId') FROM jsonb_array_elements(p_datos->'vinculos') e) THEN
        RAISE EXCEPTION 'Cada evento requiere un único grupo de demanda' USING ERRCODE='22023';
    END IF;
    IF p_desde>p_hasta OR p_hasta>current_date OR p_version<1 OR least(total,d,n,p)<0 OR suma>total
        OR (d IS NOT NULL AND n IS NOT NULL AND p IS NOT NULL AND suma<>total) THEN
        RAISE EXCEPTION 'Revisa período, versión, conteos y total informado' USING ERRCODE='22023';
    END IF;
    INSERT INTO corte_demanda(tipo_atencion_id,desde,hasta,version,datos,importado_por,importado_en)
        VALUES(p_tipo,p_desde,p_hasta,p_version,p_datos,p_actor,clock_timestamp())
        ON CONFLICT(tipo_atencion_id,desde,hasta,version) DO NOTHING;
    SELECT * INTO STRICT corte FROM corte_demanda WHERE tipo_atencion_id=p_tipo AND desde=p_desde AND hasta=p_hasta AND version=p_version;
    IF corte.datos<>p_datos THEN RAISE EXCEPTION 'Esta versión ya conserva otra importación'; END IF;
    RETURN corte.id;
END $$;

CREATE FUNCTION almacen.publicar_demanda(p_id uuid,p_actor uuid) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE c corte_demanda%ROWTYPE; servicio uuid; ficha uuid; enlaces jsonb; filas integer;
BEGIN
    SELECT t.area_id INTO STRICT servicio FROM tipo_atencion t JOIN corte_demanda x ON x.tipo_atencion_id=t.id
        WHERE x.id=p_id FOR UPDATE OF t;
    SELECT * INTO STRICT c FROM corte_demanda WHERE id=p_id FOR UPDATE;
    IF c.publicado_en IS NOT NULL THEN RETURN c.id; END IF;
    IF c.version=0 OR c.datos->>'totalInformado' IS NULL OR c.datos->>'derechohabientes' IS NULL
        OR c.datos->>'noDerechohabientes' IS NULL OR c.datos->>'pendientes' IS NULL THEN
        RAISE EXCEPTION 'La cobertura está incompleta';
    END IF;
    IF EXISTS(SELECT FROM corte_demanda x WHERE x.tipo_atencion_id=c.tipo_atencion_id AND x.vigente AND (
        (x.version>0 AND (x.datos->>'unidad',x.datos->>'definicion',x.datos->>'zonaHoraria')
            IS DISTINCT FROM (c.datos->>'unidad',c.datos->>'definicion',c.datos->>'zonaHoraria'))
        OR (x.desde<=c.hasta AND x.hasta>=c.desde AND (x.desde<>c.desde OR x.hasta<>c.hasta OR x.version>=c.version)))) THEN
        RAISE EXCEPTION 'Definición incompatible, período superpuesto o versión anterior a la vigente';
    END IF;
    enlaces:=coalesce(c.datos->'vinculos','[]'::jsonb);
    -- Serializar el uso del mismo consumo incluso entre dos tipos de atención del servicio.
    PERFORM 1 FROM consumo_reportado r WHERE r.id_evento IN (
        SELECT (e->>'eventoId')::uuid FROM jsonb_array_elements(enlaces) e) ORDER BY r.id_evento FOR UPDATE;
    IF EXISTS(SELECT FROM consumo_atribuido a JOIN corte_demanda x ON x.id=a.corte_id AND x.vigente
        JOIN jsonb_array_elements(enlaces) e ON a.id_evento=(e->>'eventoId')::uuid
        WHERE (x.tipo_atencion_id,x.desde,x.hasta) IS DISTINCT FROM (c.tipo_atencion_id,c.desde,c.hasta)) THEN
        RAISE EXCEPTION 'Ya existe una atribución vigente del evento en otro corte';
    END IF;
    INSERT INTO consumo_atribuido(corte_id,id_evento,grupo,articulo_id,unidad_base,cantidad)
        SELECT c.id,r.id_evento,e->>'grupo',a.id,a.unidad_medida,r.cantidad
        FROM jsonb_array_elements(enlaces) e JOIN consumo_reportado r ON r.id_evento=(e->>'eventoId')::uuid
        JOIN articulo a ON a.id=r.articulo_id WHERE r.area_id=servicio
        AND (r.ocurrido_en AT TIME ZONE (c.datos->>'zonaHoraria'))::date BETWEEN c.desde AND c.hasta
        AND CASE e->>'grupo' WHEN 'DERECHOHABIENTE' THEN (c.datos->>'derechohabientes')::integer
            WHEN 'NO_DERECHOHABIENTE' THEN (c.datos->>'noDerechohabientes')::integer
            WHEN 'PENDIENTE' THEN (c.datos->>'pendientes')::integer END>0;
    GET DIAGNOSTICS filas=ROW_COUNT;
    IF filas<>jsonb_array_length(enlaces) THEN RAISE EXCEPTION 'Consumo fuera del servicio, período o grupo con demanda'; END IF;
    SELECT id INTO ficha FROM ficha_consumo WHERE tipo_atencion_id=c.tipo_atencion_id AND aprobada_en IS NOT NULL
        AND vigente_desde<=c.desde ORDER BY vigente_desde DESC LIMIT 1;
    IF EXISTS(SELECT FROM ficha_consumo WHERE tipo_atencion_id=c.tipo_atencion_id AND aprobada_en IS NOT NULL
        AND ((vigente_desde>c.desde AND vigente_desde<=c.hasta) OR (id=ficha AND unidad_atencion<>c.datos->>'unidad'))) THEN ficha:=NULL; END IF;
    UPDATE corte_demanda SET vigente=false WHERE tipo_atencion_id=c.tipo_atencion_id AND desde=c.desde AND hasta=c.hasta AND vigente;
    UPDATE corte_demanda SET vigente=true,publicado_en=clock_timestamp(),publicado_por=p_actor,ficha_id=ficha WHERE id=c.id;
    INSERT INTO demanda_atencion(tipo_atencion_id,desde,hasta,grupo,cantidad,origen)
        SELECT c.tipo_atencion_id,c.desde,c.hasta,v.grupo,v.cantidad,c.datos->>'origen' FROM (VALUES
            ('DERECHOHABIENTE',(c.datos->>'derechohabientes')::integer),('NO_DERECHOHABIENTE',(c.datos->>'noDerechohabientes')::integer),
            ('PENDIENTE',(c.datos->>'pendientes')::integer)) v(grupo,cantidad)
        ON CONFLICT(tipo_atencion_id,desde,hasta,grupo) DO UPDATE SET cantidad=excluded.cantidad,origen=excluded.origen;
    RETURN c.id;
END $$;

CREATE VIEW almacen.reporte_grupos_demanda AS
SELECT c.id,c.tipo_atencion_id,t.area_id,c.desde,c.hasta,c.version,c.vigente,c.ficha_id,
    c.importado_por,c.importado_en,c.publicado_por,c.publicado_en,c.datos->>'origen' origen,c.datos->>'unidad' unidad,
    c.datos->>'definicion' definicion,c.datos->>'zonaHoraria' zona_horaria,(c.datos->>'totalInformado')::integer total_informado,
    CASE WHEN c.version=0 THEN 'LEGADO_INCOMPLETO' WHEN c.publicado_en IS NOT NULL THEN 'PUBLICADO'
        WHEN c.datos->>'totalInformado' IS NULL OR c.datos->>'derechohabientes' IS NULL OR c.datos->>'noDerechohabientes' IS NULL
        OR c.datos->>'pendientes' IS NULL THEN 'INCOMPLETO' ELSE 'IMPORTADO' END estado,
    grupos.detalle AS grupos
FROM almacen.corte_demanda c JOIN almacen.tipo_atencion t ON t.id=c.tipo_atencion_id
CROSS JOIN LATERAL (
    SELECT jsonb_agg(jsonb_build_object('grupo',g.grupo,'cantidad',g.cantidad,
        'porcentajeDemanda',round(100.0*g.cantidad/nullif((c.datos->>'totalInformado')::numeric,0),2),
        'consumoRealAtribuido',(SELECT jsonb_agg(to_jsonb(r) ORDER BY r.articulo_id) FROM (
            SELECT a.articulo_id,a.unidad_base,sum(a.cantidad) cantidad,array_agg(a.id_evento ORDER BY a.id_evento) eventos
            FROM almacen.consumo_atribuido a WHERE a.corte_id=c.id AND a.grupo=g.grupo GROUP BY a.articulo_id,a.unidad_base) r),
        'consumoEstimadoPorFicha',(SELECT jsonb_agg(jsonb_build_object('articulo_id',i.articulo_id,'unidad_base',i.unidad_base,
            'cantidad',g.cantidad*i.cantidad) ORDER BY i.articulo_id) FROM almacen.ficha_consumo_insumo i WHERE i.ficha_id=c.ficha_id)
        ) ORDER BY g.orden) detalle
    FROM (VALUES(1,'DERECHOHABIENTE',(c.datos->>'derechohabientes')::integer),
        (2,'NO_DERECHOHABIENTE',(c.datos->>'noDerechohabientes')::integer),
        (3,'PENDIENTE',(c.datos->>'pendientes')::integer)) g(orden,grupo,cantidad)
) grupos;
GRANT SELECT ON almacen.reporte_grupos_demanda TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.importar_demanda(uuid,date,date,integer,jsonb,uuid),almacen.publicar_demanda(uuid,uuid) FROM PUBLIC;
DO $$ BEGIN IF EXISTS(SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
    GRANT EXECUTE ON FUNCTION almacen.importar_demanda(uuid,date,date,integer,jsonb,uuid),almacen.publicar_demanda(uuid,uuid) TO almacen_escritor;
END IF; END $$;
COMMIT;
