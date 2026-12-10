BEGIN;
CREATE TABLE almacen.origen_recepcion (
    recepcion_id uuid PRIMARY KEY REFERENCES almacen.recepcion(id),
    tipo text NOT NULL CHECK(tipo IN ('DONACION','CANJE','TRANSFERENCIA')),
    emisor text NOT NULL CHECK(btrim(emisor)<>''),
    referencia_externa text NOT NULL CHECK(btrim(referencia_externa)<>''),
    tramite_canje_id uuid REFERENCES almacen.tramite_caducidad(id),
    estado text NOT NULL DEFAULT 'PENDIENTE' CHECK(estado IN ('PENDIENTE','AUTORIZADO','RECHAZADO')),
    solicitud jsonb NOT NULL,
    registrado_por uuid NOT NULL,
    registrado_en timestamptz NOT NULL DEFAULT now(),
    revision jsonb,
    revisado_por uuid,
    revisado_en timestamptz,
    UNIQUE(tipo,emisor,referencia_externa),
    CHECK((tipo='CANJE')=(tramite_canje_id IS NOT NULL))
);
GRANT SELECT ON almacen.origen_recepcion TO almacen_lector,almacen_escritor;
REVOKE INSERT,UPDATE,DELETE ON almacen.origen_recepcion FROM almacen_escritor;

CREATE FUNCTION almacen.registrar_recepcion_origen(p_id uuid,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE fuente origen_recepcion%ROWTYPE; recibo uuid; item jsonb; solicitud_actual jsonb;
    tipo_entrada text:=p_datos->>'tipo'; emisor_entrada text:=p_datos->>'emisor';
    referencia_entrada text:=p_datos->>'referenciaExterna'; proveedor_entrada uuid:=(p_datos->>'proveedorId')::uuid;
    canje uuid:=(p_datos->>'tramiteCanjeId')::uuid;
BEGIN
    IF p_id IS NULL OR p_actor IS NULL OR tipo_entrada IS NULL OR tipo_entrada NOT IN ('DONACION','CANJE')
      OR nullif(btrim(emisor_entrada),'') IS NULL OR nullif(btrim(referencia_entrada),'') IS NULL
      OR nullif(btrim(p_datos->>'folio'),'') IS NULL OR length(p_datos->>'folio')>20
      OR jsonb_typeof(p_datos->'partidas') IS DISTINCT FROM 'array' OR jsonb_array_length(p_datos->'partidas')=0 THEN
        RAISE EXCEPTION 'Origen o partidas incompletos';
    END IF;
    solicitud_actual:=jsonb_build_object('datos',p_datos-'id','actor',p_actor);
    PERFORM pg_advisory_xact_lock(hashtextextended(tipo_entrada||emisor_entrada||referencia_entrada,0));
    SELECT * INTO fuente FROM origen_recepcion WHERE recepcion_id=p_id;
    IF NOT FOUND THEN
        SELECT * INTO fuente FROM origen_recepcion
          WHERE tipo=tipo_entrada AND emisor=emisor_entrada AND referencia_externa=referencia_entrada;
    END IF;
    IF FOUND THEN
        IF fuente.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'El identificador o documento de origen ya tiene otros datos'; END IF;
        RETURN fuente.recepcion_id;
    END IF;
    IF tipo_entrada='CANJE' THEN
        IF NOT EXISTS(SELECT FROM tramite_caducidad WHERE id=canje AND tipo='CANJE'
          AND proveedor_id=proveedor_entrada AND estado IN ('DESPACHADO','REPUESTO_PARCIAL')) THEN
            RAISE EXCEPTION 'Indique un canje con salida confirmada y su proveedor';
        END IF;
    ELSIF canje IS NOT NULL THEN RAISE EXCEPTION 'Una donacion no corresponde a un tramite de canje'; END IF;
    IF proveedor_entrada IS NOT NULL AND NOT EXISTS(SELECT FROM proveedor WHERE id=proveedor_entrada AND activo) THEN
        RAISE EXCEPTION 'Proveedor inexistente o inactivo';
    END IF;
    INSERT INTO recepcion(id,folio,origen,proveedor_id,recibido_por)
      VALUES(p_id,p_datos->>'folio',tipo_entrada,proveedor_entrada,p_actor) RETURNING id INTO recibo;
    FOR item IN SELECT value FROM jsonb_array_elements(p_datos->'partidas') LOOP
        IF NOT EXISTS(SELECT FROM articulo WHERE id=(item->>'articuloId')::uuid AND activo)
          OR NOT EXISTS(SELECT FROM ubicacion WHERE id=(item->>'ubicacionDestinoId')::uuid AND activo AND almacen='CENTRAL')
          OR (item->>'recibida') IS NULL OR (item->>'recibida')::numeric<0
          OR (item->>'recibida')::numeric>9999999999.99 OR (item->>'recibida')::numeric<>round((item->>'recibida')::numeric,2)
          OR (item->>'condicion') IS NULL OR (item->>'condicion') NOT IN ('CORRECTA','DANADA','CADUCIDAD_CORTA','NO_CONFORME','DOCUMENTACION_INCOMPLETA') THEN
            RAISE EXCEPTION 'Partida o destino invalido';
        END IF;
        INSERT INTO recepcion_detalle(recepcion_id,articulo_id,lote,caducidad,cantidad_recibida,cantidad_aceptada,condicion,
            ubicacion_destino_id,observaciones,requiere_aceptacion_tecnica,aceptacion_tecnica)
          VALUES(recibo,(item->>'articuloId')::uuid,nullif(item->>'lote',''),(item->>'caducidad')::date,(item->>'recibida')::numeric,0,
            item->>'condicion',(item->>'ubicacionDestinoId')::uuid,item->>'observaciones',coalesce((item->>'requiereAceptacionTecnica')::boolean,false),
            CASE WHEN coalesce((item->>'requiereAceptacionTecnica')::boolean,false) THEN 'PENDIENTE' ELSE 'NO_REQUERIDA' END);
    END LOOP;
    INSERT INTO origen_recepcion(recepcion_id,tipo,emisor,referencia_externa,tramite_canje_id,solicitud,registrado_por)
       VALUES(recibo,tipo_entrada,emisor_entrada,referencia_entrada,canje,solicitud_actual,p_actor);
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
       VALUES('RECEPCION',recibo,'almacen.recepcion.origen_pendiente',
         jsonb_build_object('tipo',tipo_entrada,'emisor',emisor_entrada,'referencia',referencia_entrada,'responsableId',p_actor));
    RETURN recibo;
END $$;

CREATE FUNCTION almacen.documentar_transferencia(p_transferencia uuid,p_recepcion uuid,p_actor uuid)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE t transferencia%ROWTYPE;
BEGIN
    SELECT * INTO t FROM transferencia WHERE id=p_transferencia;
    IF NOT FOUND OR NOT EXISTS(SELECT FROM importacion_transferencia WHERE transferencia_id=p_transferencia AND recepcion_id=p_recepcion) THEN
        RAISE EXCEPTION 'La recepcion no corresponde al traslado';
    END IF;
    INSERT INTO origen_recepcion(recepcion_id,tipo,emisor,referencia_externa,solicitud,registrado_por)
       VALUES(p_recepcion,'TRANSFERENCIA',t.origen,t.id::text,jsonb_build_object('transferenciaId',t.id,'destino',t.destino),p_actor)
       ON CONFLICT(recepcion_id) DO NOTHING;
    IF FOUND THEN
        INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
          VALUES('RECEPCION',p_recepcion,'almacen.recepcion.origen_pendiente',
            jsonb_build_object('tipo','TRANSFERENCIA','emisor',t.origen,'destino',t.destino,'responsableId',p_actor,
              'diferencias',(SELECT coalesce(jsonb_agg(jsonb_build_object('detalleId',d.id,'esperada',d.cantidad_esperada,'recibida',d.cantidad_recibida)),'[]')
                 FROM recepcion_detalle d WHERE d.recepcion_id=p_recepcion AND d.cantidad_esperada IS DISTINCT FROM d.cantidad_recibida)));
    END IF;
END $$;

CREATE FUNCTION almacen.revisar_origen_recepcion(p_recepcion uuid,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE fuente origen_recepcion%ROWTYPE; revision_actual jsonb;
BEGIN
    IF p_actor IS NULL OR (p_datos->>'aprobar') IS NULL OR nullif(btrim(p_datos->>'documento'),'') IS NULL
       OR length(p_datos->>'documento')>60 OR (p_datos->>'fecha') IS NULL OR fecha_operativa() IS NULL
       OR (p_datos->>'fecha')::date>fecha_operativa()
       OR nullif(btrim(p_datos->>'emisor'),'') IS NULL OR nullif(btrim(p_datos->>'evidencia'),'') IS NULL
       OR nullif(btrim(p_datos->>'restricciones'),'') IS NULL THEN RAISE EXCEPTION 'Documento o revision del origen incompletos'; END IF;
    IF (p_datos->>'aprobar')::boolean AND (p_datos->>'restriccionesVerificadas')::boolean IS DISTINCT FROM true THEN
        RAISE EXCEPTION 'Verifique las restricciones antes de autorizar la entrada';
    END IF;
    SELECT * INTO fuente FROM origen_recepcion WHERE recepcion_id=p_recepcion FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Origen de recepcion inexistente'; END IF;
    revision_actual:=jsonb_build_object('datos',p_datos,'actor',p_actor);
    IF fuente.revision IS NOT NULL THEN
        IF fuente.revision<>revision_actual THEN RAISE EXCEPTION 'El origen ya tiene una revision documentada'; END IF;
        RETURN p_recepcion;
    END IF;
    UPDATE origen_recepcion SET revision=revision_actual,revisado_por=p_actor,revisado_en=clock_timestamp(),
       estado=CASE WHEN (p_datos->>'aprobar')::boolean THEN 'AUTORIZADO' ELSE 'RECHAZADO' END WHERE recepcion_id=p_recepcion;
    UPDATE recepcion SET documento_proveedor=p_datos->>'documento' WHERE id=p_recepcion;
    RETURN p_recepcion;
END $$;

CREATE FUNCTION almacen.validar_origen_confirmacion() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE fuente origen_recepcion%ROWTYPE;
BEGIN
    SELECT * INTO fuente FROM origen_recepcion WHERE recepcion_id=NEW.recepcion_id;
    IF FOUND THEN
        IF fuente.estado<>'AUTORIZADO' THEN RAISE EXCEPTION 'El origen permanece pendiente o rechazado; falta autorizacion documental'; END IF;
        IF fuente.tipo='CANJE' AND NOT EXISTS(SELECT FROM reposicion_canje
             WHERE recepcion_id=NEW.recepcion_id AND tramite_id=fuente.tramite_canje_id) THEN
            RAISE EXCEPTION 'Confirme la reposicion mediante el tramite CU-13 correspondiente';
        END IF;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER origen_recepcion_confirmar BEFORE INSERT ON almacen.recepcion_confirmacion
FOR EACH ROW EXECUTE FUNCTION almacen.validar_origen_confirmacion();

-- Solo CU-07: conservar la incidencia a notificar al clasificar diferencias.
-- El bloqueo de la recepcion en validar_recepcion serializa los reintentos.
CREATE FUNCTION almacen.notificar_diferencias_origen() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE fuente origen_recepcion%ROWTYPE; diferencias jsonb; aviso jsonb;
BEGIN
    SELECT * INTO fuente FROM origen_recepcion WHERE recepcion_id=NEW.id;
    IF NOT FOUND OR NEW.validada_en IS NULL THEN RETURN NEW; END IF;
    SELECT jsonb_agg(jsonb_build_object('detalleId',d.id,'esperada',d.cantidad_esperada,
      'recibida',d.cantidad_recibida,'aceptada',d.cantidad_aceptada,'rechazada',d.cantidad_rechazada,
      'retenida',d.cantidad_retenida,'motivo',d.motivo_diferencia,'disposicion',d.disposicion_diferencia) ORDER BY d.id)
      INTO diferencias FROM recepcion_detalle d WHERE d.recepcion_id=NEW.id
      AND (d.cantidad_rechazada>0 OR d.cantidad_retenida>0
        OR (d.cantidad_esperada IS NOT NULL AND d.cantidad_esperada<>d.cantidad_recibida));
    IF diferencias IS NOT NULL THEN
      aviso:=jsonb_build_object('tipo',fuente.tipo,'responsableId',fuente.registrado_por,
        'validadoPor',NEW.validada_por,'diferencias',diferencias);
      IF NOT EXISTS(SELECT FROM outbox_evento WHERE agregado_id=NEW.id
        AND tipo_evento='almacen.recepcion.diferencias_origen' AND payload=aviso) THEN
        INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
          VALUES('RECEPCION',NEW.id,'almacen.recepcion.diferencias_origen',aviso);
      END IF;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER diferencias_origen_recepcion AFTER UPDATE OF validada_en ON almacen.recepcion
FOR EACH ROW EXECUTE FUNCTION almacen.notificar_diferencias_origen();
REVOKE ALL ON FUNCTION almacen.notificar_diferencias_origen() FROM PUBLIC;

CREATE OR REPLACE FUNCTION almacen.importar_transferencia(p_id uuid,p_folio text,p_usuario uuid,p_partidas jsonb)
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
        PERFORM documentar_transferencia(p_id,previa.recepcion_id,p_usuario);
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
    WHERE (x->>'recibida')::numeric BETWEEN 0 AND d.cantidad_enviada;
    GET DIAGNOSTICS numero=ROW_COUNT;
    IF numero<>jsonb_array_length(p_partidas) THEN RAISE EXCEPTION 'Revise diferencias de cantidad, partidas y destino antes de importar'; END IF;
    INSERT INTO importacion_transferencia VALUES(p_id,recibo,solicitud_actual);
    PERFORM documentar_transferencia(p_id,recibo,p_usuario);
    RETURN recibo;
END $$;
CREATE OR REPLACE FUNCTION almacen.reponer_canje(p_id uuid,p_recepcion uuid,p_operacion uuid,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE t tramite_caducidad%ROWTYPE; anterior reposicion_canje%ROWTYPE; articulo_original uuid;
        cantidad_nueva numeric; cantidad_previa numeric;
BEGIN
    SELECT * INTO t FROM tramite_caducidad WHERE id=p_id FOR UPDATE;
    IF NOT FOUND OR t.tipo<>'CANJE' OR t.salida_id IS NULL THEN RAISE EXCEPTION 'Canje sin salida confirmada'; END IF;
    SELECT * INTO anterior FROM reposicion_canje WHERE recepcion_id=p_recepcion;
    IF FOUND THEN
        IF ROW(anterior.tramite_id,anterior.operacion_id,anterior.responsable) IS DISTINCT FROM ROW(p_id,p_operacion,p_actor) THEN
            RAISE EXCEPTION 'Recepcion ya vinculada con otros datos';
        END IF;
        RETURN p_recepcion;
    END IF;
    IF t.estado NOT IN ('DESPACHADO','REPUESTO_PARCIAL') THEN RAISE EXCEPTION 'Canje no admite mas reposiciones'; END IF;
    PERFORM 1 FROM recepcion WHERE id=p_recepcion AND proveedor_id=t.proveedor_id
       AND nullif(btrim(documento_proveedor),'') IS NOT NULL FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Recepcion sin documento o proveedor incompatible'; END IF;
    IF EXISTS(SELECT FROM recepcion_confirmacion WHERE recepcion_id=p_recepcion) THEN
        RAISE EXCEPTION 'Vincule la reposicion antes de confirmar para validar saldo y movimiento juntos';
    END IF;
    SELECT articulo_id INTO articulo_original FROM existencia WHERE id=t.existencia_id;
    IF EXISTS(SELECT FROM recepcion_detalle d LEFT JOIN ubicacion u ON u.id=d.ubicacion_destino_id
       WHERE d.recepcion_id=p_recepcion AND d.cantidad_aceptada>0
         AND (d.articulo_id<>articulo_original OR d.caducidad IS NULL OR d.caducidad<=fecha_operativa()
              OR u.almacen IS DISTINCT FROM 'CENTRAL')) THEN
        RAISE EXCEPTION 'Reposicion debe ser del mismo articulo, vigente y con destino CENTRAL';
    END IF;
    SELECT coalesce(sum(cantidad_aceptada),0) INTO cantidad_nueva FROM recepcion_detalle WHERE recepcion_id=p_recepcion;
    SELECT coalesce(sum(cantidad),0) INTO cantidad_previa FROM reposicion_canje WHERE tramite_id=p_id;
    IF cantidad_nueva<=0 OR cantidad_previa+cantidad_nueva>t.cantidad THEN RAISE EXCEPTION 'Cantidad de reposicion incompatible'; END IF;
    INSERT INTO reposicion_canje(recepcion_id,tramite_id,operacion_id,responsable,cantidad)
       VALUES(p_recepcion,p_id,p_operacion,p_actor,cantidad_nueva);
    PERFORM confirmar_recepcion(p_recepcion,p_operacion,p_actor);
    UPDATE tramite_caducidad SET estado=CASE WHEN cantidad_previa+cantidad_nueva=t.cantidad THEN 'REPUESTO' ELSE 'REPUESTO_PARCIAL' END WHERE id=p_id;
    RETURN p_recepcion;
END $$;
REVOKE ALL ON FUNCTION almacen.registrar_recepcion_origen(uuid,jsonb,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.registrar_recepcion_origen(uuid,jsonb,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.documentar_transferencia(uuid,uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.documentar_transferencia(uuid,uuid,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.revisar_origen_recepcion(uuid,jsonb,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.revisar_origen_recepcion(uuid,jsonb,uuid) TO almacen_escritor;
COMMIT;
