-- Usar una base de pruebas con v2, migraciones 003 a 015 y politica de caducidad.
BEGIN;
DO $$
DECLARE t uuid:=gen_random_uuid(); d uuid:=gen_random_uuid(); u uuid:=gen_random_uuid();
        a uuid:=gen_random_uuid(); actor uuid:=gen_random_uuid(); op uuid:=gen_random_uuid();
        r uuid; detalle uuid; partidas jsonb; folio text:=left(t::text,20);
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
    SELECT a,folio,'Prueba CU-07',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(u,folio,'CENTRAL');
    INSERT INTO almacen.transferencia(id,folio,origen,destino,estado,registrado_por)
        VALUES(t,folio,'ALMACEN EMISOR','CENTRAL','DESPACHADA',actor);
    INSERT INTO almacen.transferencia_detalle(id,transferencia_id,articulo_id,cantidad_enviada) VALUES(d,t,a,100);
    partidas:=jsonb_build_array(jsonb_build_object('detalleId',d,'recibida',95,'ubicacionId',u,
        'condicion','CORRECTA','requiereAceptacionTecnica',false));
    BEGIN
        PERFORM almacen.importar_transferencia(t,folio,actor,jsonb_set(partidas,'{0,recibida}','101'));
        RAISE EXCEPTION 'Se acepto un excedente' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    r:=almacen.importar_transferencia(t,folio,actor,partidas);
    IF r IS DISTINCT FROM almacen.importar_transferencia(t,folio,actor,partidas) THEN
        RAISE EXCEPTION 'Importacion duplicada';
    END IF;
    BEGIN
        PERFORM almacen.importar_transferencia(t,'OTRO',actor,partidas);
        RAISE EXCEPTION 'Se acepto una captura distinta' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    SELECT id INTO STRICT detalle FROM almacen.recepcion_detalle WHERE recepcion_id=r AND cantidad_esperada=100 AND cantidad_recibida=95 AND cantidad_aceptada=0;
    IF EXISTS (SELECT FROM almacen.existencia WHERE articulo_id=a) THEN RAISE EXCEPTION 'Saldo antes de confirmar'; END IF;
    PERFORM almacen.validar_recepcion(r,actor,jsonb_build_array(jsonb_build_object('detalleId',detalle,
        'aceptada',95,'retenida',0,'rechazada',0)));
    PERFORM almacen.revisar_origen_recepcion(r,jsonb_build_object('aprobar',true,'documento','TRASLADO-TEST',
        'fecha',current_date-1,'emisor','Almacen emisor','evidencia','EVIDENCIA','restricciones','Faltante documentado','restriccionesVerificadas',true),actor);
    PERFORM almacen.confirmar_recepcion(r,op,actor);
    r:=almacen.importar_transferencia(t,folio,actor,partidas);
    PERFORM almacen.confirmar_recepcion(r,op,actor);
    IF (SELECT cantidad FROM almacen.existencia WHERE articulo_id=a AND ubicacion_id=u) IS DISTINCT FROM 95
        OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=r AND cantidad=95)<>1
        OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=r)<>1 THEN
        RAISE EXCEPTION 'Saldo o movimientos incorrectos';
    END IF;
END $$;
ROLLBACK;
