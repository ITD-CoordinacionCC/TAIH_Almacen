BEGIN;
INSERT INTO almacen.politica_caducidad(unica,zona_horaria,dias_aviso) VALUES(true,'America/Mexico_City',30)
 ON CONFLICT(unica) DO UPDATE SET zona_horaria=excluded.zona_horaria,dias_aviso=excluded.dias_aviso;
DO $$
DECLARE a uuid:=gen_random_uuid(); z uuid:=gen_random_uuid(); e uuid:=gen_random_uuid(); l uuid:=gen_random_uuid();
    actor uuid:=gen_random_uuid(); pedido uuid:=gen_random_uuid(); partida uuid:=gen_random_uuid();
    reserva uuid:=gen_random_uuid(); orden uuid:=gen_random_uuid(); hoy date:=almacen.fecha_operativa();
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
        SELECT a,left(a::text,20),'Prueba CU-11',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(z,left(z::text,20),'CENTRAL');
    INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(l,a,'L1',hoy+30);
    INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(e,a,l,z,100);
    INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por)
        VALUES(pedido,left(pedido::text,20),actor,'PISO',actor);
    INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada) VALUES(partida,pedido,a,5);
    INSERT INTO almacen.reserva_inventario(id,requisicion_detalle_id,existencia_id,cantidad,creado_por) VALUES(reserva,partida,e,5,actor);
    INSERT INTO almacen.salida(id,folio,tipo,requisicion_id,entregado_por) VALUES(orden,left(orden::text,20),'SURTIMIENTO',pedido,actor);
    INSERT INTO almacen.salida_detalle(salida_id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(orden,a,l,z,5);
    UPDATE almacen.lote SET caducidad=hoy WHERE id=l;
    BEGIN
        UPDATE almacen.existencia SET cantidad=cantidad-5 WHERE id=e;
        INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
        VALUES('SALIDA',a,l,z,5,95,'SALIDA',orden,actor);
        RAISE EXCEPTION 'Despacho permitido' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE 'Surtimiento bloqueado:%' THEN RAISE; END IF;
    END;
    BEGIN
        INSERT INTO almacen.reserva_inventario(requisicion_detalle_id,existencia_id,cantidad,creado_por) VALUES(partida,e,1,actor);
        RAISE EXCEPTION 'Reserva permitida' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE 'Surtimiento bloqueado:%' THEN RAISE; END IF;
    END;
    IF NOT EXISTS(SELECT FROM almacen.v_existencia_disponible WHERE id=e AND cantidad=100 AND disponible=0)
      OR EXISTS(SELECT FROM almacen.alerta_inventario WHERE lote_id=l) THEN RAISE EXCEPTION 'Saldo o alerta incorrectos'; END IF;
    PERFORM almacen.evaluar_caducidades();
    PERFORM almacen.evaluar_caducidades();
    IF (SELECT count(*) FROM almacen.alerta_inventario WHERE lote_id=l AND tipo='CADUCADO')<>1 THEN RAISE EXCEPTION 'Alerta incorrecta'; END IF;
    UPDATE almacen.lote SET caducidad=hoy+30 WHERE id=l;
    PERFORM almacen.evaluar_caducidades();
    IF NOT EXISTS(SELECT FROM almacen.alerta_inventario WHERE lote_id=l AND tipo='PROXIMO_CADUCAR') THEN RAISE EXCEPTION 'Sin aviso previo'; END IF;
    UPDATE almacen.lote SET caducidad=NULL WHERE id=l;
    UPDATE almacen.politica_caducidad SET ultima_evaluacion=now()-interval '4 hours';
    PERFORM almacen.evaluar_caducidades();
    IF NOT EXISTS(SELECT FROM almacen.outbox_evento WHERE agregado_id=e AND tipo_evento='almacen.caducidad.fecha_ausente')
      OR NOT EXISTS(SELECT FROM almacen.outbox_evento WHERE tipo_evento='almacen.caducidad.evaluacion_retrasada') THEN
      RAISE EXCEPTION 'Falta incidencia'; END IF;
END $$;
ROLLBACK;
