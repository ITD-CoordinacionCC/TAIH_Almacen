BEGIN;
CREATE TABLE almacen.plan_inventario_fisico (
    conteo_id uuid PRIMARY KEY REFERENCES almacen.conteo_fisico(id),
    ubicaciones uuid[] NOT NULL,
    articulos uuid[] NOT NULL,
    contadores uuid[] NOT NULL,
    solicitud jsonb NOT NULL,
    planificado_por uuid NOT NULL,
    planificado_en timestamptz NOT NULL DEFAULT now(),
    corte_en timestamptz,
    movimiento_corte bigint,
    abierto_por uuid,
    foto_equipos jsonb,
    CHECK((corte_en IS NULL AND movimiento_corte IS NULL AND abierto_por IS NULL)
       OR (corte_en IS NOT NULL AND movimiento_corte IS NOT NULL AND abierto_por IS NOT NULL))
);
GRANT SELECT ON almacen.plan_inventario_fisico TO almacen_lector,almacen_escritor;

CREATE FUNCTION almacen.planificar_inventario(p_id uuid,p_folio text,p_tipo text,p_fecha date,
    p_responsable uuid,p_zonas uuid[],p_articulos uuid[],p_contadores uuid[],p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE solicitud_actual jsonb; previa plan_inventario_fisico%ROWTYPE;
BEGIN
    IF p_id IS NULL OR p_actor IS NULL OR p_responsable IS NULL OR p_fecha IS NULL
       OR p_tipo IS NULL OR p_tipo NOT IN ('GENERAL','CICLICO','SELECTIVO')
       OR nullif(btrim(p_folio),'') IS NULL OR length(p_folio)>20
       OR coalesce(cardinality(p_zonas),0)=0 OR p_articulos IS NULL OR coalesce(cardinality(p_contadores),0)=0
       OR array_position(p_zonas,NULL) IS NOT NULL OR array_position(p_articulos,NULL) IS NOT NULL
       OR array_position(p_contadores,NULL) IS NOT NULL THEN RAISE EXCEPTION 'Plan de inventario incompleto'; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_id::text,0));
    p_zonas:=ARRAY(SELECT DISTINCT x FROM unnest(p_zonas) x ORDER BY x);
    p_articulos:=ARRAY(SELECT DISTINCT x FROM unnest(p_articulos) x ORDER BY x);
    p_contadores:=ARRAY(SELECT DISTINCT x FROM unnest(p_contadores) x ORDER BY x);
    solicitud_actual:=jsonb_build_object('folio',p_folio,'tipo',p_tipo,'fecha',p_fecha,'responsable',p_responsable,
        'ubicaciones',p_zonas,'articulos',p_articulos,'contadores',p_contadores,'actor',p_actor);
    SELECT * INTO previa FROM plan_inventario_fisico WHERE conteo_id=p_id;
    IF FOUND THEN
        IF previa.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'Identificador reutilizado con otro plan'; END IF;
        RETURN p_id;
    END IF;
    IF EXISTS(SELECT FROM unnest(p_zonas) z WHERE NOT EXISTS(SELECT FROM ubicacion WHERE id=z AND almacen='CENTRAL' AND activo))
       OR EXISTS(SELECT FROM unnest(p_articulos) a WHERE NOT EXISTS(SELECT FROM articulo WHERE id=a)) THEN
        RAISE EXCEPTION 'Alcance con zona o articulo inexistente, o zona fuera de CENTRAL';
    END IF;
    INSERT INTO conteo_fisico(id,folio,tipo,programado_para,responsable_id)
       VALUES(p_id,p_folio,p_tipo,p_fecha,p_responsable);
    INSERT INTO plan_inventario_fisico(conteo_id,ubicaciones,articulos,contadores,solicitud,planificado_por)
       VALUES(p_id,p_zonas,p_articulos,p_contadores,solicitud_actual,p_actor);
    RETURN p_id;
END $$;

CREATE FUNCTION almacen.abrir_inventario(p_id uuid,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE p plan_inventario_fisico%ROWTYPE; c conteo_fisico%ROWTYPE; instante timestamptz; marca bigint;
BEGIN
    SELECT * INTO c FROM conteo_fisico WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Inventario inexistente'; END IF;
    SELECT * INTO p FROM plan_inventario_fisico WHERE conteo_id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Conteo anterior sin alcance documentado; conciliar antes de abrir'; END IF;
    IF p_actor IS NULL OR NOT (p_actor=c.responsable_id OR p_actor=ANY(p.contadores)) THEN
        RAISE EXCEPTION 'El operador no esta asignado al inventario';
    END IF;
    IF p.corte_en IS NOT NULL THEN RETURN p_id; END IF;
    IF c.estado<>'PROGRAMADO' THEN RAISE EXCEPTION 'Estado no permite abrir el inventario'; END IF;
    -- Pausa breve de escrituras para una foto consistente y una marca global de movimientos.
    -- La pausa termina al commit; el alcance sigue operando con trazabilidad posterior.
    LOCK TABLE existencia,movimiento,equipo_hospitalario IN SHARE MODE;
    IF EXISTS(SELECT FROM unnest(p.ubicaciones) z WHERE NOT EXISTS(SELECT FROM ubicacion WHERE id=z AND almacen='CENTRAL' AND activo)) THEN
       RAISE EXCEPTION 'Revise las zonas antes de abrir el conteo';
    END IF;
    instante:=clock_timestamp();
    SELECT coalesce(max(id),0) INTO marca FROM movimiento;
    INSERT INTO conteo_detalle(conteo_id,articulo_id,lote_id,ubicacion_id,cantidad_sistema)
       SELECT p_id,e.articulo_id,e.lote_id,e.ubicacion_id,e.cantidad FROM existencia e
       WHERE e.ubicacion_id=ANY(p.ubicaciones)
         AND (cardinality(p.articulos)=0 OR e.articulo_id=ANY(p.articulos));
    UPDATE plan_inventario_fisico SET corte_en=instante,movimiento_corte=marca,abierto_por=p_actor,
       foto_equipos=(SELECT coalesce(jsonb_agg(to_jsonb(e) ORDER BY e.id),'[]') FROM equipo_hospitalario e
          WHERE e.ubicacion_id=ANY(p.ubicaciones) AND (cardinality(p.articulos)=0 OR e.articulo_id=ANY(p.articulos)))
       WHERE conteo_id=p_id;
    UPDATE conteo_fisico SET estado='EN_CONTEO',iniciado_en=instante WHERE id=p_id;
    RETURN p_id;
END $$;
REVOKE ALL ON FUNCTION almacen.planificar_inventario(uuid,text,text,date,uuid,uuid[],uuid[],uuid[],uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION almacen.abrir_inventario(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.planificar_inventario(uuid,text,text,date,uuid,uuid[],uuid[],uuid[],uuid),
    almacen.abrir_inventario(uuid,uuid) TO almacen_escritor;
COMMIT;
