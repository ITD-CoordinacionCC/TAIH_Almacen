BEGIN;
DO $$
DECLARE articulo uuid:=gen_random_uuid(); sorpresa uuid:=gen_random_uuid(); articulo_equipo uuid:=gen_random_uuid();
    zona uuid:=gen_random_uuid(); vacia uuid:=gen_random_uuid(); equipo uuid:=gen_random_uuid(); inventario uuid:=gen_random_uuid();
    original uuid:=gen_random_uuid(); segundo uuid:=gen_random_uuid(); autoriza uuid:=gen_random_uuid();
    cap_material uuid:=gen_random_uuid(); cap_vacia uuid:=gen_random_uuid(); cap_equipo uuid:=gen_random_uuid();
    inv_material uuid:=gen_random_uuid(); inv_vacia uuid:=gen_random_uuid(); operacion uuid:=gen_random_uuid(); detalle uuid;
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
      SELECT articulo,left(articulo::text,20),'Prueba cierre',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
      SELECT sorpresa,left(sorpresa::text,20),'Prueba sobrante',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
      SELECT articulo_equipo,left(articulo_equipo::text,20),'Prueba equipo',id,'PZA','EQUIPO' FROM almacen.categoria WHERE clave='EQUIPO';
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(zona,left(zona::text,20),'CENTRAL'),(vacia,left(vacia::text,20),'CENTRAL');
    INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(articulo,vacia,3);
    INSERT INTO almacen.equipo_hospitalario(id,articulo_id,numero_inventario,numero_serie,ubicacion_id)
      VALUES(equipo,articulo_equipo,equipo::text,'SERIE-CIERRE',zona);
    PERFORM almacen.planificar_inventario(inventario,left(inventario::text,20),'GENERAL',current_date,
      original,ARRAY[zona,vacia],ARRAY[]::uuid[],ARRAY[original,segundo],original);
    PERFORM almacen.abrir_inventario(inventario,original);
    PERFORM almacen.capturar_inventario(inventario,cap_material,
      jsonb_build_object('tipo','MATERIAL','ubicacionId',zona,'articuloId',sorpresa,'cantidad',5),original);
    PERFORM almacen.capturar_inventario(inventario,cap_vacia,
      jsonb_build_object('tipo','ZONA_VACIA','ubicacionId',vacia,'cantidad',0),original);
    PERFORM almacen.capturar_inventario(inventario,cap_equipo,
      jsonb_build_object('tipo','EQUIPO','ubicacionId',zona,'equipoId',equipo,'cantidad',1),original);
    PERFORM almacen.gestionar_investigacion(inv_material,'ORDENAR',
      jsonb_build_object('capturaId',cap_material,'contadorId',segundo,'motivo','Sobrante identificado'),original);
    PERFORM almacen.gestionar_investigacion(inv_material,'RECONTAR',jsonb_build_object('cantidad',5,'evidencia','RECONTEO-1'),segundo);
    PERFORM almacen.gestionar_investigacion(inv_material,'RESOLVER',
      jsonb_build_object('causa','Sobrante documentado','propuesta','Ajuste positivo','evidencia','DOCUMENTO-1','autoridad','Control'),original);
    PERFORM almacen.gestionar_investigacion(inv_vacia,'ORDENAR',
      jsonb_build_object('capturaId',cap_vacia,'contadorId',segundo,'motivo','Zona vacia'),original);
    PERFORM almacen.gestionar_investigacion(inv_vacia,'RECONTAR',jsonb_build_object('cantidad',0,'evidencia','RECONTEO-2'),segundo);
    PERFORM almacen.gestionar_investigacion(inv_vacia,'RESOLVER',
      jsonb_build_object('causa','Faltante documentado','propuesta','Ajuste negativo','evidencia','DOCUMENTO-2','autoridad','Control'),original);
    SELECT id INTO detalle FROM almacen.conteo_detalle WHERE conteo_id=inventario;
    PERFORM almacen.cerrar_inventario(inventario,operacion,autoriza,'DICTAMEN','Control de prueba',jsonb_build_array(
      jsonb_build_object('capturaId',cap_material,'investigacionId',inv_material,'saldoEsperado',0,'cantidadAprobada',5,'justificacion','Sobrante','evidencia','E1'),
      jsonb_build_object('capturaId',cap_vacia,'detalleId',detalle,'investigacionId',inv_vacia,'saldoEsperado',3,'cantidadAprobada',0,'justificacion','Faltante','evidencia','E2'),
      jsonb_build_object('capturaId',cap_equipo,'equipoId',equipo,'saldoEsperado',1,'cantidadAprobada',1,'justificacion','Serie conforme','evidencia','E3')
    ));
    IF (SELECT cantidad FROM almacen.existencia WHERE articulo_id=sorpresa AND ubicacion_id=zona) IS DISTINCT FROM 5
      OR (SELECT cantidad FROM almacen.existencia WHERE articulo_id=articulo AND ubicacion_id=vacia) IS DISTINCT FROM 0
      OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=inventario AND tipo IN ('AJUSTE_POSITIVO','AJUSTE_NEGATIVO'))<>2
      OR NOT EXISTS(SELECT FROM almacen.equipo_hospitalario WHERE id=equipo AND ubicacion_id=zona AND estado_custodia='ALMACEN')
      OR NOT EXISTS(SELECT FROM almacen.conteo_fisico WHERE id=inventario AND estado='CERRADO') THEN
      RAISE EXCEPTION 'Cierre de sobrante, zona vacia o equipo incorrecto';
    END IF;
END $$;
ROLLBACK;
