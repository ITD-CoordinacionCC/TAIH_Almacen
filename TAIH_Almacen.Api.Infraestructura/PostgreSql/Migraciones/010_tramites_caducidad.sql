BEGIN;
ALTER TABLE almacen.salida DROP CONSTRAINT salida_tipo_check;
ALTER TABLE almacen.salida ADD CONSTRAINT salida_tipo_check CHECK
    (tipo IN ('SURTIMIENTO','TRASPASO_SUBALMACEN','DEVOLUCION_PROVEEDOR','MERMA','REDISTRIBUCION'));
CREATE TABLE almacen.tramite_caducidad (
    id uuid PRIMARY KEY,
    tipo text NOT NULL CHECK(tipo IN ('CANJE','REDISTRIBUCION')),
    existencia_id uuid NOT NULL REFERENCES almacen.existencia(id),
    cantidad numeric(12,2) NOT NULL CHECK(cantidad>0),
    destino text NOT NULL CHECK(btrim(destino)<>''),
    proveedor_id uuid REFERENCES almacen.proveedor(id),
    folio_salida varchar(20) NOT NULL UNIQUE,
    solicitud jsonb NOT NULL,
    creado_por uuid NOT NULL,
    creado_en timestamptz NOT NULL DEFAULT now(),
    estado text NOT NULL DEFAULT 'PENDIENTE',
    decision jsonb,
    decidido_por uuid,
    decidido_en timestamptz,
    salida_id uuid UNIQUE REFERENCES almacen.salida(id),
    acuse jsonb,
    CHECK(tipo<>'CANJE' OR proveedor_id IS NOT NULL)
);
CREATE TABLE almacen.reposicion_canje (
    recepcion_id uuid PRIMARY KEY REFERENCES almacen.recepcion(id),
    tramite_id uuid NOT NULL REFERENCES almacen.tramite_caducidad(id),
    operacion_id uuid NOT NULL UNIQUE,
    responsable uuid NOT NULL,
    cantidad numeric(12,2) NOT NULL CHECK(cantidad>0),
    registrado_en timestamptz NOT NULL DEFAULT now()
);
GRANT SELECT ON almacen.tramite_caducidad,almacen.reposicion_canje TO almacen_lector,almacen_escritor;

CREATE FUNCTION almacen.crear_tramite_caducidad(p_id uuid,p_tipo text,p_existencia uuid,p_cantidad numeric,
    p_destino text,p_proveedor uuid,p_folio text,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE previa tramite_caducidad%ROWTYPE; vence date; solicitud_actual jsonb;
BEGIN
    IF p_actor IS NULL OR p_id IS NULL OR p_tipo NOT IN ('CANJE','REDISTRIBUCION') OR p_cantidad IS NULL
       OR p_cantidad<=0 OR p_cantidad<>round(p_cantidad,2) OR nullif(btrim(p_destino),'') IS NULL
       OR nullif(btrim(p_folio),'') IS NULL OR length(p_folio)>20 THEN RAISE EXCEPTION 'Datos del tramite incompletos'; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_id::text,0));
    solicitud_actual:=jsonb_build_object('tipo',p_tipo,'existencia',p_existencia,'cantidad',p_cantidad,
        'destino',p_destino,'proveedor',p_proveedor,'folio',p_folio,'actor',p_actor);
    SELECT * INTO previa FROM tramite_caducidad WHERE id=p_id;
    IF FOUND THEN
        IF previa.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'Identificador reutilizado con otros datos'; END IF;
        RETURN p_id;
    END IF;
    SELECT l.caducidad INTO vence FROM existencia e JOIN ubicacion u ON u.id=e.ubicacion_id
      JOIN lote l ON l.id=e.lote_id
      WHERE e.id=p_existencia AND u.almacen='CENTRAL' AND e.cantidad>=p_cantidad FOR UPDATE OF e;
    IF NOT FOUND OR vence IS NULL OR fecha_operativa() IS NULL THEN RAISE EXCEPTION 'Existencia o fecha no verificable'; END IF;
    IF NOT EXISTS(SELECT FROM politica_caducidad WHERE vence<=fecha_operativa()+dias_aviso)
       OR (p_tipo='REDISTRIBUCION' AND vence<=fecha_operativa()) THEN
        RAISE EXCEPTION 'Caducidad incompatible con el tramite';
    END IF;
    IF p_tipo='CANJE' AND NOT EXISTS(SELECT FROM proveedor WHERE id=p_proveedor AND activo) THEN RAISE EXCEPTION 'Proveedor inexistente o inactivo'; END IF;
    INSERT INTO tramite_caducidad(id,tipo,existencia_id,cantidad,destino,proveedor_id,folio_salida,solicitud,creado_por)
       VALUES(p_id,p_tipo,p_existencia,p_cantidad,p_destino,p_proveedor,p_folio,solicitud_actual,p_actor);
    RETURN p_id;
END $$;

CREATE FUNCTION almacen.resolver_tramite_caducidad(p_id uuid,p_aprobar boolean,p_emisor text,p_fecha date,
    p_referencia text,p_evidencia text,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE t tramite_caducidad%ROWTYPE; documento jsonb;
BEGIN
    IF p_aprobar IS NULL OR p_actor IS NULL OR p_fecha IS NULL OR p_fecha>fecha_operativa()
      OR nullif(btrim(p_emisor),'') IS NULL OR nullif(btrim(p_referencia),'') IS NULL
      OR nullif(btrim(p_evidencia),'') IS NULL THEN RAISE EXCEPTION 'Aceptacion o resolucion documental incompleta'; END IF;
    SELECT * INTO t FROM tramite_caducidad WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Tramite inexistente'; END IF;
    documento:=jsonb_build_object('aprobar',p_aprobar,'emisor',p_emisor,'fecha',p_fecha,
       'referencia',p_referencia,'evidencia',p_evidencia,'actor',p_actor);
    IF t.decision IS NOT NULL THEN
        IF t.decision<>documento THEN RAISE EXCEPTION 'El tramite ya tiene resolucion'; END IF;
        RETURN p_id;
    END IF;
    IF t.estado<>'PENDIENTE' THEN RAISE EXCEPTION 'Estado incompatible'; END IF;
    UPDATE tramite_caducidad SET decision=documento,decidido_por=p_actor,decidido_en=now(),
       estado=CASE WHEN p_aprobar THEN 'AUTORIZADO' ELSE 'RECHAZADO' END WHERE id=p_id;
    RETURN p_id;
END $$;

-- Excepcion limitada al movimiento que produce el procedimiento autorizado CU-13.
CREATE FUNCTION almacen.es_devolucion_canje(p_tabla text,p_fila jsonb) RETURNS boolean
LANGUAGE sql STABLE SET search_path=almacen,pg_temp AS $$
    SELECT EXISTS(
        SELECT FROM tramite_caducidad t JOIN existencia e ON e.id=t.existencia_id
        WHERE t.tipo='CANJE' AND t.estado='DESPACHANDO' AND t.decision->>'aprobar'='true'
          AND (p_fila->>'articulo_id')::uuid=e.articulo_id
          AND (p_fila->>'lote_id')::uuid=e.lote_id
          AND (p_fila->>'ubicacion_id')::uuid=e.ubicacion_id
          AND (p_fila->>'cantidad')::numeric=t.cantidad
          AND ((p_tabla='salida_detalle' AND (p_fila->>'salida_id')::uuid=t.salida_id)
            OR (p_tabla='movimiento' AND p_fila->>'tipo'='SALIDA'
              AND p_fila->>'referencia_tipo'='CANJE' AND (p_fila->>'referencia_id')::uuid=t.id))
    )
$$;
CREATE OR REPLACE FUNCTION almacen.impedir_despacho_retenido() RETURNS trigger
LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE saldo uuid;
BEGIN
    IF TG_OP='INSERT' AND almacen.es_devolucion_canje(TG_TABLE_NAME,to_jsonb(NEW)) THEN RETURN NEW; END IF;

    IF TG_TABLE_NAME='reserva_inventario' THEN
        IF NEW.estado<>'CONSUMIDA' THEN RETURN NEW; END IF;
        IF TG_OP='UPDATE' AND OLD.estado='LIBERADA' THEN RAISE EXCEPTION 'Reserva liberada; requiere reasignacion'; END IF;
        SELECT id INTO saldo FROM existencia WHERE id=NEW.existencia_id FOR UPDATE;
    ELSE
        IF TG_TABLE_NAME='movimiento' THEN
            IF NEW.tipo NOT IN ('SALIDA','TRASPASO_SALIDA') THEN RETURN NEW; END IF;
            IF NEW.referencia_tipo='REUBICACION' AND NEW.tipo='TRASPASO_SALIDA' THEN RETURN NEW; END IF;
        END IF;
        SELECT id INTO saldo FROM existencia WHERE articulo_id=NEW.articulo_id AND ubicacion_id=NEW.ubicacion_id
          AND lote_id IS NOT DISTINCT FROM NEW.lote_id FOR UPDATE;
    END IF;
    IF EXISTS(SELECT FROM cuarentena WHERE existencia_id=saldo AND resuelta_en IS NULL) THEN
        RAISE EXCEPTION 'Despacho detenido por cuarentena abierta';
    END IF;
    RETURN NEW;
END $$;
CREATE OR REPLACE FUNCTION almacen.validar_caducidad_surtimiento() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE articulo_uuid uuid; lote_uuid uuid; ubicacion_uuid uuid; vence date; controla boolean;
BEGIN
    IF TG_OP='INSERT' AND almacen.es_devolucion_canje(TG_TABLE_NAME,to_jsonb(NEW)) THEN RETURN NEW; END IF;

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

CREATE FUNCTION almacen.despachar_tramite_caducidad(p_id uuid,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE t tramite_caducidad%ROWTYPE; e existencia%ROWTYPE; vence date; salida_nueva uuid;
        reservado numeric; retenido numeric; saldo_nuevo numeric;
BEGIN
    SELECT * INTO t FROM tramite_caducidad WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Tramite inexistente'; END IF;
    IF t.salida_id IS NOT NULL THEN
        IF NOT EXISTS(SELECT FROM salida WHERE id=t.salida_id AND entregado_por=p_actor) THEN RAISE EXCEPTION 'Responsable distinto en reintento'; END IF;
        RETURN t.salida_id;
    END IF;
    IF p_actor IS NULL OR t.estado<>'AUTORIZADO' THEN RAISE EXCEPTION 'Se requiere aceptacion documental antes de despachar'; END IF;
    SELECT * INTO STRICT e FROM existencia WHERE id=t.existencia_id FOR UPDATE;
    SELECT caducidad INTO vence FROM lote WHERE id=e.lote_id FOR SHARE;
    IF fecha_operativa() IS NULL THEN RAISE EXCEPTION 'Configure la fecha operativa'; END IF;
    IF t.tipo='REDISTRIBUCION' AND (vence>fecha_operativa()) IS NOT TRUE THEN RAISE EXCEPTION 'No redistribuir vencidos'; END IF;
    SELECT coalesce(sum(cantidad),0) INTO reservado FROM reserva_inventario WHERE existencia_id=e.id AND estado='ACTIVA';
    SELECT coalesce(sum(cantidad),0) INTO retenido FROM cuarentena WHERE existencia_id=e.id AND resuelta_en IS NULL;
    IF t.cantidad>e.cantidad-reservado-retenido THEN
        RAISE EXCEPTION 'Conciliar reservas o resolver cuarentena antes de entregar al proveedor o destino';
    END IF;
    INSERT INTO salida(folio,tipo,entregado_por) VALUES(t.folio_salida,
        CASE WHEN t.tipo='CANJE' THEN 'DEVOLUCION_PROVEEDOR' ELSE 'REDISTRIBUCION' END,p_actor)
        RETURNING id INTO salida_nueva;
    UPDATE tramite_caducidad SET estado='DESPACHANDO',salida_id=salida_nueva WHERE id=t.id;
    INSERT INTO salida_detalle(salida_id,articulo_id,lote_id,ubicacion_id,cantidad)
       VALUES(salida_nueva,e.articulo_id,e.lote_id,e.ubicacion_id,t.cantidad);
    UPDATE existencia SET cantidad=cantidad-t.cantidad,version=version+1,actualizado_en=now()
       WHERE id=e.id RETURNING cantidad INTO saldo_nuevo;
    INSERT INTO movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
       VALUES('SALIDA',e.articulo_id,e.lote_id,e.ubicacion_id,t.cantidad,saldo_nuevo,
         CASE WHEN t.tipo='CANJE' THEN 'CANJE' ELSE 'REDISTRIBUCION' END,t.id,p_actor);
    UPDATE tramite_caducidad SET estado='DESPACHADO' WHERE id=t.id;
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
       VALUES('TRAMITE_CADUCIDAD',t.id,'almacen.caducidad.salida_confirmada',
         jsonb_build_object('salidaId',salida_nueva,'tipo',t.tipo,'destino',t.destino,'cantidad',t.cantidad));
    RETURN salida_nueva;
END $$;

CREATE FUNCTION almacen.reponer_canje(p_id uuid,p_recepcion uuid,p_operacion uuid,p_actor uuid)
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
    PERFORM confirmar_recepcion(p_recepcion,p_operacion,p_actor);
    INSERT INTO reposicion_canje(recepcion_id,tramite_id,operacion_id,responsable,cantidad)
       VALUES(p_recepcion,p_id,p_operacion,p_actor,cantidad_nueva);
    UPDATE tramite_caducidad SET estado=CASE WHEN cantidad_previa+cantidad_nueva=t.cantidad THEN 'REPUESTO' ELSE 'REPUESTO_PARCIAL' END WHERE id=p_id;
    RETURN p_recepcion;
END $$;

CREATE FUNCTION almacen.acusar_redistribucion(p_id uuid,p_aceptada boolean,p_folio text,p_evidencia text,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE t tramite_caducidad%ROWTYPE; datos jsonb;
BEGIN
    SELECT * INTO t FROM tramite_caducidad WHERE id=p_id FOR UPDATE;
    IF NOT FOUND OR t.tipo<>'REDISTRIBUCION' OR t.salida_id IS NULL THEN RAISE EXCEPTION 'Redistribucion sin salida'; END IF;
    IF p_actor IS NULL OR p_aceptada IS NULL OR nullif(btrim(p_folio),'') IS NULL OR nullif(btrim(p_evidencia),'') IS NULL THEN RAISE EXCEPTION 'Acuse incompleto'; END IF;
    datos:=jsonb_build_object('aceptada',p_aceptada,'folio',p_folio,'evidencia',p_evidencia,'actor',p_actor);
    IF t.acuse IS NOT NULL THEN
        IF t.acuse<>datos THEN RAISE EXCEPTION 'Acuse ya registrado'; END IF;
        RETURN p_id;
    END IF;
    UPDATE tramite_caducidad SET acuse=datos,estado=CASE WHEN p_aceptada THEN 'RECIBIDO_DESTINO' ELSE 'RECHAZADO_DESTINO' END WHERE id=p_id;
    RETURN p_id;
END $$;
REVOKE ALL ON FUNCTION almacen.crear_tramite_caducidad(uuid,text,uuid,numeric,text,uuid,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.crear_tramite_caducidad(uuid,text,uuid,numeric,text,uuid,text,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.resolver_tramite_caducidad(uuid,boolean,text,date,text,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.resolver_tramite_caducidad(uuid,boolean,text,date,text,text,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.despachar_tramite_caducidad(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.despachar_tramite_caducidad(uuid,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.reponer_canje(uuid,uuid,uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.reponer_canje(uuid,uuid,uuid,uuid) TO almacen_escritor;
REVOKE ALL ON FUNCTION almacen.acusar_redistribucion(uuid,boolean,text,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.acusar_redistribucion(uuid,boolean,text,text,uuid) TO almacen_escritor;
COMMIT;
