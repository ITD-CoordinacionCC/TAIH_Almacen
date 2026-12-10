BEGIN;
INSERT INTO almacen.politica_caducidad(unica,zona_horaria,dias_aviso) VALUES(true,'America/Mexico_City',30)
 ON CONFLICT(unica) DO UPDATE SET zona_horaria=excluded.zona_horaria,dias_aviso=excluded.dias_aviso;
DO $$
DECLARE a uuid:=gen_random_uuid(); z uuid:=gen_random_uuid(); e uuid:=gen_random_uuid(); l uuid:=gen_random_uuid();
    actor uuid:=gen_random_uuid(); proveedor uuid:=gen_random_uuid(); t uuid:=gen_random_uuid();
    r uuid:=gen_random_uuid(); d uuid:=gen_random_uuid(); op uuid:=gen_random_uuid(); s uuid;
    t_rechazo uuid:=gen_random_uuid(); t_redis uuid:=gen_random_uuid();
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
        SELECT a,left(a::text,20),'Prueba CU-13',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(z,left(z::text,20),'CENTRAL');
    INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(l,a,'VENCIDO',almacen.fecha_operativa()-1);
    INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(e,a,l,z,100);
    INSERT INTO almacen.proveedor(id,razon_social) VALUES(proveedor,'Proveedor de prueba');
    PERFORM almacen.crear_tramite_caducidad(t,'CANJE',e,10,'PROVEEDOR',proveedor,left(t::text,20),actor);
    BEGIN
        PERFORM almacen.despachar_tramite_caducidad(t,actor);
        RAISE EXCEPTION 'Despacho sin aceptacion' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    PERFORM almacen.resolver_tramite_caducidad(t,true,'Proveedor',almacen.fecha_operativa(),'ACEPTACION-1','DOCUMENTO-1',actor);
    s:=almacen.despachar_tramite_caducidad(t,actor);
    IF s IS DISTINCT FROM almacen.despachar_tramite_caducidad(t,actor) THEN RAISE EXCEPTION 'Salida duplicada'; END IF;
    IF NOT EXISTS(SELECT FROM almacen.existencia WHERE id=e AND cantidad=90)
      OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=t)<>1
      OR NOT EXISTS(SELECT FROM almacen.v_existencia_disponible WHERE id=e AND disponible=0)
      THEN RAISE EXCEPTION 'Saldo original o movimiento de salida incorrecto'; END IF;
    BEGIN
        INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
          VALUES('SALIDA',a,l,z,1,89,'SALIDA',s,actor);
        RAISE EXCEPTION 'Surtimiento vencido permitido' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    INSERT INTO almacen.recepcion(id,folio,proveedor_id,documento_proveedor,recibido_por)
       VALUES(r,left(r::text,20),proveedor,'REPOSICION-1',actor);
    INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,lote,caducidad,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
       VALUES(d,r,a,'NUEVO',current_date+365,10,0,'CORRECTA',z);
    PERFORM almacen.validar_recepcion(r,actor,jsonb_build_array(jsonb_build_object('detalleId',d,'aceptada',10,'rechazada',0,'retenida',0)));
    PERFORM almacen.reponer_canje(t,r,op,actor);
    PERFORM almacen.reponer_canje(t,r,op,actor);
    IF NOT EXISTS(SELECT FROM almacen.tramite_caducidad WHERE id=t AND estado='REPUESTO')
       OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=r AND tipo='ENTRADA')<>1
       OR NOT EXISTS(SELECT FROM almacen.v_existencia_disponible v JOIN almacen.lote l ON l.id=v.lote_id WHERE v.articulo_id=a AND l.lote='NUEVO' AND v.cantidad=10 AND v.disponible=10)
       THEN RAISE EXCEPTION 'Reposicion o reintento incorrectos'; END IF;
    PERFORM almacen.crear_tramite_caducidad(t_rechazo,'CANJE',e,5,'PROVEEDOR',proveedor,left(t_rechazo::text,20),actor);
    PERFORM almacen.resolver_tramite_caducidad(t_rechazo,false,'Proveedor',almacen.fecha_operativa(),'NEGADO','MOTIVO-1',actor);
    BEGIN
        PERFORM almacen.despachar_tramite_caducidad(t_rechazo,actor);
        RAISE EXCEPTION 'Despacho rechazado permitido' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN
        PERFORM almacen.crear_tramite_caducidad(t_redis,'REDISTRIBUCION',e,1,'DESTINO-AUTORIZADO',null,left(t_redis::text,20),actor);
        RAISE EXCEPTION 'Redistribucion vencida permitida' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
END $$;
ROLLBACK;
