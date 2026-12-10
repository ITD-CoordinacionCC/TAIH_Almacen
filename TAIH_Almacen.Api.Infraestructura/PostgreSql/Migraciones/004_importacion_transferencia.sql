BEGIN;
CREATE TABLE almacen.importacion_transferencia (
    transferencia_id uuid PRIMARY KEY REFERENCES almacen.transferencia(id),
    recepcion_id uuid NOT NULL UNIQUE REFERENCES almacen.recepcion(id),
    solicitud jsonb NOT NULL
);
GRANT SELECT, INSERT ON almacen.importacion_transferencia TO almacen_escritor;
GRANT SELECT ON almacen.importacion_transferencia TO almacen_lector;

CREATE FUNCTION almacen.importar_transferencia(p_id uuid,p_folio text,p_usuario uuid,p_partidas jsonb)
RETURNS uuid LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE traslado transferencia%ROWTYPE; previa importacion_transferencia%ROWTYPE;
        solicitud_actual jsonb; recibo uuid; numero integer;
BEGIN
    SELECT * INTO traslado FROM transferencia WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Transferencia inexistente'; END IF;
    SELECT jsonb_build_object('folio',p_folio,'partidas',jsonb_agg(x ORDER BY x->>'detalleId'))
      INTO solicitud_actual FROM jsonb_array_elements(p_partidas) x;
    SELECT * INTO previa FROM importacion_transferencia WHERE transferencia_id=p_id;
    IF FOUND THEN
        IF previa.solicitud <> solicitud_actual THEN RAISE EXCEPTION 'La transferencia ya fue importada con otros datos'; END IF;
        RETURN previa.recepcion_id;
    END IF;
    IF traslado.estado <> 'DESPACHADA' OR traslado.destino <> 'CENTRAL' OR btrim(traslado.origen)='' THEN
        RAISE EXCEPTION 'Se requiere una transferencia despachada al almacen CENTRAL con origen identificado';
    END IF;
    SELECT count(*) INTO numero FROM transferencia_detalle WHERE transferencia_id=p_id;
    IF numero=0 OR numero<>jsonb_array_length(p_partidas)
        OR numero<>(SELECT count(DISTINCT x->>'detalleId') FROM jsonb_array_elements(p_partidas) x) THEN
        RAISE EXCEPTION 'Se requiere cada partida del traslado una vez';
    END IF;
    INSERT INTO recepcion(folio,origen,recibido_por) VALUES(p_folio,'TRANSFERENCIA',p_usuario)
        ON CONFLICT(folio) DO NOTHING RETURNING id INTO recibo;
    IF recibo IS NULL THEN RAISE EXCEPTION 'Folio de recepcion ocupado'; END IF;
    INSERT INTO recepcion_detalle(recepcion_id,articulo_id,lote,caducidad,cantidad_esperada,cantidad_recibida,cantidad_aceptada,
        condicion,ubicacion_destino_id,requiere_aceptacion_tecnica,aceptacion_tecnica)
    SELECT recibo,d.articulo_id,l.lote,l.caducidad,d.cantidad_enviada,(x->>'recibida')::numeric,0,
        x->>'condicion',u.id,(x->>'requiereAceptacionTecnica')::boolean,
        CASE WHEN (x->>'requiereAceptacionTecnica')::boolean THEN 'PENDIENTE' ELSE 'NO_REQUERIDA' END
    FROM jsonb_array_elements(p_partidas) x
    JOIN transferencia_detalle d ON d.id=(x->>'detalleId')::uuid AND d.transferencia_id=p_id
    LEFT JOIN lote l ON l.id=d.lote_id
    JOIN ubicacion u ON u.id=(x->>'ubicacionId')::uuid AND u.activo AND u.almacen='CENTRAL'
    WHERE (x->>'recibida')::numeric=d.cantidad_enviada;
    GET DIAGNOSTICS numero=ROW_COUNT;
    IF numero<>jsonb_array_length(p_partidas) THEN RAISE EXCEPTION 'Revise diferencias de cantidad, partidas y destino antes de importar'; END IF;
    INSERT INTO importacion_transferencia VALUES(p_id,recibo,solicitud_actual);
    RETURN recibo;
END $$;
REVOKE ALL ON FUNCTION almacen.importar_transferencia(uuid,text,uuid,jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.importar_transferencia(uuid,text,uuid,jsonb) TO almacen_escritor;
COMMIT;
