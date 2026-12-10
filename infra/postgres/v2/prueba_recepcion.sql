-- Ejecutar solo en una base de pruebas con la migracion 003 aplicada.
-- Todos los datos de esta prueba se revierten al terminar.
BEGIN;
DO $$
DECLARE
 c uuid := gen_random_uuid(); a uuid := gen_random_uuid(); u uuid := gen_random_uuid();
 r uuid := gen_random_uuid(); d uuid := gen_random_uuid(); actor uuid := gen_random_uuid();
 op uuid := gen_random_uuid(); otro uuid := gen_random_uuid(); v_lote uuid;
 cantidad_final numeric; cantidad_movimiento numeric; total_movimientos integer;
BEGIN
 INSERT INTO almacen.categoria(id,clave,nombre) VALUES(c, left(c::text,20), 'Prueba');
 INSERT INTO almacen.unidad_medida(clave,nombre) VALUES(left(c::text,10),'Prueba');
 INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
 VALUES(a,left(a::text,30),'Prueba',c,left(c::text,10),true);
 INSERT INTO almacen.ubicacion(id,almacen,clave) VALUES(u,'CENTRAL',left(u::text,30));
 INSERT INTO almacen.recepcion(id,folio,origen,recibido_por) VALUES(r,left(r::text,20),'DONACION',actor);
 INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,lote,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
 VALUES(d,r,a,'LOTE-TEST',100,0,'CORRECTA',u);
 INSERT INTO almacen.lote(articulo_id,lote) VALUES(a,'LOTE-TEST') RETURNING id INTO v_lote;
 INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES(a,v_lote,u,10);
 PERFORM set_config('role','almacen_escritor',true);
 BEGIN
  PERFORM almacen.validar_recepcion(r,actor,jsonb_build_array(jsonb_build_object('detalleId',d,'aceptada',95,'rechazada',4,'retenida',0,'motivo','rechazo','disposicion','separado')));
  RAISE EXCEPTION 'La clasificacion incorrecta debio fallar';
 EXCEPTION WHEN SQLSTATE 'P0001' THEN
  IF SQLERRM <> 'Clasificacion invalida' THEN RAISE; END IF;
 END;
 PERFORM almacen.validar_recepcion(r,actor,jsonb_build_array(jsonb_build_object('detalleId',d,'aceptada',95,'rechazada',5,'retenida',0,'motivo','rechazo','disposicion','separado')));
 PERFORM almacen.confirmar_recepcion(r,op,actor);
 IF almacen.confirmar_recepcion(r,op,actor) <> r THEN RAISE EXCEPTION 'El reintento no devolvio la recepcion'; END IF;
 BEGIN
  PERFORM almacen.confirmar_recepcion(r,otro,actor);
  RAISE EXCEPTION 'La confirmacion con otro identificador debio fallar';
 EXCEPTION WHEN SQLSTATE 'P0001' THEN
  IF SQLERRM <> 'Recepcion ya confirmada con otra operacion' THEN RAISE; END IF;
 END;
 BEGIN
  PERFORM almacen.confirmar_recepcion(r,op,gen_random_uuid());
  RAISE EXCEPTION 'La reutilizacion con otro usuario debio fallar';
 EXCEPTION WHEN SQLSTATE 'P0001' THEN
  IF SQLERRM <> 'Identificador reutilizado con datos distintos' THEN RAISE; END IF;
 END;
 SELECT cantidad INTO cantidad_final FROM almacen.existencia WHERE articulo_id=a AND lote_id=v_lote AND ubicacion_id=u;
 SELECT count(*), max(cantidad) INTO total_movimientos,cantidad_movimiento FROM almacen.movimiento WHERE referencia_id=r AND articulo_id=a AND lote_id=v_lote AND ubicacion_id=u;
 IF cantidad_final <> 105 OR total_movimientos <> 1 OR cantidad_movimiento <> 95 THEN
  RAISE EXCEPTION 'Saldo o movimiento incorrecto';
 END IF;
 RAISE NOTICE 'Saldo inicial: 10; saldo final: %; movimientos: %; cantidad: %', cantidad_final,total_movimientos,cantidad_movimiento;
END $$;
ROLLBACK;
