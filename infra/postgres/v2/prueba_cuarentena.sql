BEGIN;
DO $$
DECLARE a uuid:=gen_random_uuid(); z uuid:=gen_random_uuid(); e uuid:=gen_random_uuid(); l uuid:=gen_random_uuid();
    actor uuid:=gen_random_uuid(); pedido uuid:=gen_random_uuid(); partida uuid:=gen_random_uuid();
    reserva uuid:=gen_random_uuid(); op uuid:=gen_random_uuid(); revision uuid:=gen_random_uuid();
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
        SELECT a,left(a::text,20),'Prueba CU-10',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(z,left(z::text,20),'CENTRAL');
    INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(l,a,'L1');
    INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(e,a,l,z,100);
    INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por)
        VALUES(pedido,left(pedido::text,20),actor,'PISO',actor);
    INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada) VALUES(partida,pedido,a,60);
    INSERT INTO almacen.reserva_inventario(id,requisicion_detalle_id,existencia_id,cantidad,creado_por) VALUES(reserva,partida,e,60,actor);
    INSERT INTO almacen.salida(id,folio,tipo,requisicion_id,entregado_por) VALUES(op,left(op::text,20),'SURTIMIENTO',pedido,actor);
    INSERT INTO almacen.salida_detalle(salida_id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(op,a,l,z,10);
    IF NOT almacen.solicitar_cuarentena(op,e,30,'Danado','E-1',actor) THEN RAISE EXCEPTION 'No bloqueo'; END IF;
    PERFORM almacen.solicitar_cuarentena(op,e,30,'Danado','E-1',actor);
    IF NOT almacen.solicitar_cuarentena(revision,e,20,'Revision','E-2',actor) THEN RAISE EXCEPTION 'No detecto reserva'; END IF;
    IF NOT EXISTS(SELECT FROM almacen.solicitud_cuarentena WHERE id=revision AND reservas_revision=ARRAY[reserva] AND cuarentena_id IS NOT NULL)
        OR NOT EXISTS(SELECT FROM almacen.v_existencia_disponible WHERE id=e AND cantidad=100 AND reservada=0 AND cuarentena=50 AND disponible=50)
        THEN RAISE EXCEPTION 'Saldos o revision incorrectos'; END IF;
    BEGIN
        UPDATE almacen.existencia SET cantidad=cantidad-10 WHERE id=e;
        INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
        VALUES('SALIDA',a,l,z,10,90,'SALIDA',op,actor);
        RAISE EXCEPTION 'Despacho permitido' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM<>'Despacho detenido por cuarentena abierta' THEN RAISE; END IF;
    END;
    IF (SELECT cantidad FROM almacen.existencia WHERE id=e)<>100 OR EXISTS(SELECT FROM almacen.movimiento WHERE referencia_id=op)
      OR (SELECT count(*) FROM almacen.outbox_evento WHERE correlation_id IN (op,revision))<>2 THEN
        RAISE EXCEPTION 'Fallo atomicidad o duplicacion de aviso';
    END IF;
END $$;
ROLLBACK;
