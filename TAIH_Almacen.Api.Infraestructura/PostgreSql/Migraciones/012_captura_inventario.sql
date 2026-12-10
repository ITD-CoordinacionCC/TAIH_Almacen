BEGIN;
CREATE TABLE almacen.captura_inventario_fisico (
    id uuid PRIMARY KEY,
    conteo_id uuid NOT NULL REFERENCES almacen.conteo_fisico(id),
    ubicacion_id uuid NOT NULL REFERENCES almacen.ubicacion(id),
    tipo text NOT NULL CHECK(tipo IN ('MATERIAL','EQUIPO','ZONA_VACIA')),
    articulo_id uuid REFERENCES almacen.articulo(id),
    lote_id uuid,
    equipo_id uuid REFERENCES almacen.equipo_hospitalario(id),
    detalle_id uuid REFERENCES almacen.conteo_detalle(id),
    cantidad numeric(12,2) CHECK(cantidad>=0),
    cantidad_corte numeric(12,2),
    diferencia numeric(12,2) GENERATED ALWAYS AS (cantidad-cantidad_corte) STORED,
    observacion text,
    incidencia text,
    referencia text,
    identificacion jsonb,
    inesperado boolean NOT NULL,
    estado text NOT NULL CHECK(estado IN ('CAPTURADO','PENDIENTE')),
    resuelve_id uuid UNIQUE REFERENCES almacen.captura_inventario_fisico(id),
    responsable uuid NOT NULL,
    registrado_en timestamptz NOT NULL DEFAULT now(),
    solicitud jsonb NOT NULL,
    FOREIGN KEY(lote_id,articulo_id) REFERENCES almacen.lote(id,articulo_id),
    CHECK(estado<>'CAPTURADO' OR cantidad IS NOT NULL)
);
CREATE UNIQUE INDEX captura_material_unica ON almacen.captura_inventario_fisico(conteo_id,ubicacion_id,articulo_id,lote_id)
    NULLS NOT DISTINCT WHERE tipo='MATERIAL' AND estado='CAPTURADO';
CREATE UNIQUE INDEX captura_equipo_unica ON almacen.captura_inventario_fisico(conteo_id,ubicacion_id,equipo_id)
    WHERE tipo='EQUIPO' AND estado='CAPTURADO';
CREATE UNIQUE INDEX equipo_encontrado_unico ON almacen.captura_inventario_fisico(conteo_id,equipo_id)
    WHERE tipo='EQUIPO' AND estado='CAPTURADO' AND cantidad=1;
CREATE UNIQUE INDEX captura_zona_vacia_unica ON almacen.captura_inventario_fisico(conteo_id,ubicacion_id)
    WHERE tipo='ZONA_VACIA' AND estado='CAPTURADO';
GRANT SELECT ON almacen.captura_inventario_fisico TO almacen_escritor,almacen_lector;

CREATE FUNCTION almacen.capturar_inventario(p_conteo uuid,p_id uuid,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE c conteo_fisico%ROWTYPE; p plan_inventario_fisico%ROWTYPE; previa captura_inventario_fisico%ROWTYPE;
    d conteo_detalle%ROWTYPE; equipo equipo_hospitalario%ROWTYPE; a articulo%ROWTYPE;
    zona uuid:=(p_datos->>'ubicacionId')::uuid; articulo_uuid uuid:=(p_datos->>'articuloId')::uuid;
    lote_uuid uuid:=(p_datos->>'loteId')::uuid; equipo_uuid uuid:=(p_datos->>'equipoId')::uuid;
    resuelve uuid:=(p_datos->>'resuelveId')::uuid; unidades numeric:=(p_datos->>'cantidad')::numeric;
    clase text:=p_datos->>'tipo'; nota text:=p_datos->>'observacion'; incidente text:=p_datos->>'incidencia';
    etiqueta text:=p_datos->>'referencia'; estado_captura text; corte numeric; detalle_uuid uuid;
    inesperado boolean:=false; identidad jsonb; solicitud_actual jsonb;
BEGIN
    IF p_id IS NULL OR p_actor IS NULL OR zona IS NULL OR clase IS NULL OR clase NOT IN ('MATERIAL','EQUIPO','ZONA_VACIA')
      OR unidades<0 OR unidades>9999999999.99 OR unidades<>round(unidades,2)
      OR (incidente IS NOT NULL AND incidente NOT IN ('LECTURA_ILEGIBLE','SIN_REFERENCIA','INCOMPLETO'))
      OR (incidente IS NULL AND unidades IS NULL)
      OR (incidente IS NOT NULL AND nullif(btrim(nota),'') IS NULL) THEN
        RAISE EXCEPTION 'Captura incompleta o cantidades invalidas';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_id::text,0));
    SELECT * INTO c FROM conteo_fisico WHERE id=p_conteo FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Inventario inexistente'; END IF;
    SELECT * INTO p FROM plan_inventario_fisico WHERE conteo_id=p_conteo;
    IF NOT FOUND OR NOT (zona=ANY(p.ubicaciones))
       OR NOT (p_actor=c.responsable_id OR p_actor=ANY(p.contadores)) THEN
        RAISE EXCEPTION 'Operador o zona fuera del alcance asignado';
    END IF;
    solicitud_actual:=jsonb_build_object('conteo',p_conteo,'actor',p_actor,'datos',p_datos);
    SELECT * INTO previa FROM captura_inventario_fisico WHERE id=p_id;
    IF FOUND THEN
        IF previa.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'Identificador de captura reutilizado con otros datos'; END IF;
        RETURN p_id;
    END IF;
    IF c.estado<>'EN_CONTEO' OR p.corte_en IS NULL THEN RAISE EXCEPTION 'El inventario no esta abierto para captura'; END IF;
    IF resuelve IS NOT NULL THEN
        IF incidente IS NOT NULL OR NOT EXISTS(SELECT FROM captura_inventario_fisico
             WHERE id=resuelve AND conteo_id=p_conteo AND ubicacion_id=zona AND estado='PENDIENTE')
           OR EXISTS(SELECT FROM captura_inventario_fisico WHERE resuelve_id=resuelve) THEN
            RAISE EXCEPTION 'La incidencia no puede resolverse con esta captura';
        END IF;
    END IF;
    IF articulo_uuid IS NOT NULL AND NOT EXISTS(SELECT FROM articulo WHERE id=articulo_uuid) THEN
        RAISE EXCEPTION 'Articulo inexistente; use referencia encontrada e incidencia';
    END IF;
    IF lote_uuid IS NOT NULL AND (articulo_uuid IS NULL OR NOT EXISTS(SELECT FROM lote WHERE id=lote_uuid AND articulo_id=articulo_uuid)) THEN
        RAISE EXCEPTION 'Identifique el articulo y su lote, o registre la incidencia';
    END IF;
    IF clase='ZONA_VACIA' THEN
        IF unidades IS DISTINCT FROM 0 OR articulo_uuid IS NOT NULL OR lote_uuid IS NOT NULL OR equipo_uuid IS NOT NULL
          OR incidente IS NOT NULL THEN RAISE EXCEPTION 'Zona vacia requiere cero unidades y ninguna identificacion'; END IF;
        IF EXISTS(SELECT FROM captura_inventario_fisico WHERE conteo_id=p_conteo AND ubicacion_id=zona AND estado='CAPTURADO')
          OR EXISTS(SELECT FROM conteo_detalle WHERE conteo_id=p_conteo AND ubicacion_id=zona AND cantidad_contada IS NOT NULL) THEN
            RAISE EXCEPTION 'La zona ya tiene un conteo original; investigue mediante reconteo';
        END IF;
        -- No sumar unidades heterogeneas de articulos distintos como una sola diferencia.
        corte:=NULL;
    ELSE
        IF EXISTS(SELECT FROM captura_inventario_fisico WHERE conteo_id=p_conteo AND ubicacion_id=zona AND tipo='ZONA_VACIA' AND estado='CAPTURADO') THEN
            RAISE EXCEPTION 'La zona ya fue declarada vacia; investigue mediante reconteo';
        END IF;
        IF clase='EQUIPO' THEN
            IF lote_uuid IS NOT NULL OR (unidades IS NOT NULL AND unidades NOT IN (0,1)) THEN RAISE EXCEPTION 'Un equipo se cuenta individualmente'; END IF;
            IF equipo_uuid IS NOT NULL THEN
                SELECT * INTO equipo FROM equipo_hospitalario WHERE id=equipo_uuid;
                IF NOT FOUND OR (articulo_uuid IS NOT NULL AND articulo_uuid<>equipo.articulo_id) THEN RAISE EXCEPTION 'Equipo no corresponde al articulo'; END IF;
                articulo_uuid:=equipo.articulo_id;
                identidad:=jsonb_build_object('numeroInventario',equipo.numero_inventario,'numeroSerie',equipo.numero_serie);
                SELECT CASE WHEN EXISTS(SELECT FROM jsonb_array_elements(p.foto_equipos) x
                    WHERE (x->>'id')::uuid=equipo_uuid AND (x->>'ubicacion_id')::uuid=zona) THEN 1 ELSE 0 END INTO corte;
                inesperado:=corte=0;
            END IF;
        ELSE
            IF equipo_uuid IS NOT NULL THEN RAISE EXCEPTION 'Use captura de equipo para una serie'; END IF;
        END IF;
        IF (clase='MATERIAL' AND articulo_uuid IS NULL) OR (clase='EQUIPO' AND equipo_uuid IS NULL) THEN
            IF incidente IS NULL OR nullif(btrim(etiqueta),'') IS NULL THEN RAISE EXCEPTION 'Material sin identificar requiere incidencia y referencia encontrada'; END IF;
            inesperado:=true;
        ELSE
            SELECT * INTO a FROM articulo WHERE id=articulo_uuid;
            IF NOT FOUND OR (clase='MATERIAL' AND a.tipo='EQUIPO') THEN RAISE EXCEPTION 'Articulo incompatible con la captura'; END IF;
            IF lote_uuid IS NOT NULL AND NOT EXISTS(SELECT FROM lote WHERE id=lote_uuid AND articulo_id=articulo_uuid) THEN
                RAISE EXCEPTION 'Lote no corresponde al articulo';
            END IF;
            IF clase='MATERIAL' AND a.controla_lote AND lote_uuid IS NULL AND incidente IS NULL THEN
                RAISE EXCEPTION 'Registre el lote o marque pendiente por identificacion';
            END IF;
            IF clase='MATERIAL' THEN
                SELECT * INTO d FROM conteo_detalle WHERE conteo_id=p_conteo AND ubicacion_id=zona
                   AND articulo_id=articulo_uuid AND lote_id IS NOT DISTINCT FROM lote_uuid;
                IF FOUND THEN
                    detalle_uuid:=d.id;
                    corte:=d.cantidad_sistema;
                    IF incidente IS NULL AND d.cantidad_contada IS NOT NULL THEN
                        RAISE EXCEPTION 'La partida ya tiene un conteo original; investigue mediante reconteo';
                    END IF;
                ELSE
                    inesperado:=true;
                    IF (NOT a.controla_lote OR lote_uuid IS NOT NULL)
                       AND (cardinality(p.articulos)=0 OR articulo_uuid=ANY(p.articulos)) THEN corte:=0; END IF;
                END IF;
            END IF;
            IF cardinality(p.articulos)>0 AND NOT (articulo_uuid=ANY(p.articulos)) THEN
                incidente:='FUERA_ALCANCE';
                inesperado:=true;
                corte:=NULL;
            END IF;
        END IF;
    END IF;
    estado_captura:=CASE WHEN incidente IS NULL THEN 'CAPTURADO' ELSE 'PENDIENTE' END;
    IF resuelve IS NOT NULL AND estado_captura<>'CAPTURADO' THEN RAISE EXCEPTION 'La nueva captura sigue pendiente'; END IF;
    INSERT INTO captura_inventario_fisico(id,conteo_id,ubicacion_id,tipo,articulo_id,lote_id,equipo_id,detalle_id,cantidad,cantidad_corte,
        observacion,incidencia,referencia,identificacion,inesperado,estado,resuelve_id,responsable,solicitud)
       VALUES(p_id,p_conteo,zona,clase,articulo_uuid,lote_uuid,equipo_uuid,detalle_uuid,unidades,corte,
         nota,incidente,etiqueta,identidad,inesperado,estado_captura,resuelve,p_actor,solicitud_actual);
    IF estado_captura='CAPTURADO' THEN
        IF clase='ZONA_VACIA' THEN
            UPDATE conteo_detalle SET cantidad_contada=0 WHERE conteo_id=p_conteo AND ubicacion_id=zona;
        ELSIF detalle_uuid IS NOT NULL THEN
            UPDATE conteo_detalle SET cantidad_contada=unidades WHERE id=detalle_uuid;
        END IF;
    END IF;
    RETURN p_id;
END $$;
REVOKE ALL ON FUNCTION almacen.capturar_inventario(uuid,uuid,jsonb,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.capturar_inventario(uuid,uuid,jsonb,uuid) TO almacen_escritor;
COMMIT;
