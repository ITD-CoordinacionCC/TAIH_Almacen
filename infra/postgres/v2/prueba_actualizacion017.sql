-- Prueba de actualizacion en dos fases, ejecutada solo por el runner temporal.
DO $$
DECLARE a uuid:=gen_random_uuid(); u uuid:=gen_random_uuid(); t uuid:=gen_random_uuid();
 d uuid:=gen_random_uuid(); actor uuid:=gen_random_uuid(); r uuid; linea uuid;
BEGIN
 IF current_database() NOT LIKE 'pendientes_recepcion_%' THEN RAISE EXCEPTION 'Esta fixture requiere la base temporal del runner'; END IF;
 INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
 SELECT a,'TEST-UPGRADE017','Prueba de actualizacion',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
 INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(u,'TEST-UPGRADE017','CENTRAL');
 INSERT INTO almacen.transferencia(id,folio,origen,destino,estado,registrado_por)
 VALUES(t,'TEST-UPGRADE017','EXTERNO','CENTRAL','DESPACHADA',actor);
 INSERT INTO almacen.transferencia_detalle(id,transferencia_id,articulo_id,cantidad_enviada) VALUES(d,t,a,20);
 r:=almacen.importar_transferencia(t,'TEST-UPGRADE017',actor,jsonb_build_array(jsonb_build_object(
 'detalleId',d,'recibida',18,'ubicacionId',u,'condicion','CORRECTA','requiereAceptacionTecnica',false)));
 SELECT id INTO linea FROM almacen.recepcion_detalle WHERE recepcion_id=r;
 PERFORM almacen.validar_recepcion(r,actor,jsonb_build_array(jsonb_build_object(
 'detalleId',linea,'aceptada',18,'rechazada',0,'retenida',0)));
 PERFORM almacen.revisar_origen_recepcion(r,jsonb_build_object('aprobar',true,'documento','DOC-UPGRADE',
 'fecha',current_date-1,'emisor','Emisor','evidencia','Evidencia','restricciones','Sin pendientes','restriccionesVerificadas',true),actor);
 PERFORM almacen.confirmar_recepcion(r,gen_random_uuid(),actor);
END $$;
-- DESPUES_DE_017
DO $$
DECLARE t uuid; r uuid; op uuid; actor uuid; saldo numeric;
BEGIN
 SELECT it.transferencia_id,it.recepcion_id,c.id_operacion,c.confirmado_por INTO t,r,op,actor
 FROM almacen.importacion_transferencia it JOIN almacen.recepcion_confirmacion c ON c.recepcion_id=it.recepcion_id
 JOIN almacen.transferencia tr ON tr.id=it.transferencia_id WHERE tr.folio='TEST-UPGRADE017';
 IF (SELECT estado FROM almacen.transferencia WHERE id=t)<>'RECIBIDA'
 OR (SELECT cantidad_recibida FROM almacen.transferencia_detalle WHERE transferencia_id=t)<>18 THEN
  RAISE EXCEPTION '017 no sincronizo el traslado historico confirmado'; END IF;
 PERFORM almacen.confirmar_recepcion(r,op,actor);
 SELECT e.cantidad INTO saldo FROM almacen.existencia e JOIN almacen.articulo a ON a.id=e.articulo_id WHERE a.clave='TEST-UPGRADE017';
 IF saldo<>18 OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=r)<>1 THEN
  RAISE EXCEPTION '017 altero el saldo o duplico la entrada historica'; END IF;
 IF EXISTS(SELECT FROM almacen.outbox_evento WHERE agregado_id=t AND tipo_evento IN
 ('almacen.transferencia.conciliada','almacen.transferencia.diferencia_detectada')) THEN
  RAISE EXCEPTION '017 invento un evento historico'; END IF;
END $$;
