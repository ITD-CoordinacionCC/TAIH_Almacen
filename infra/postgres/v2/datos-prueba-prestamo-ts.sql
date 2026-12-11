-- SOLO integracion/pruebas, administrador, despues de migracion 024.
-- No cambia de base. No reactiva, repone ni libera una pieza ya usada.
BEGIN;
SET LOCAL search_path=almacen,pg_catalog;
SELECT pg_advisory_xact_lock(hashtextextended('almacen:semilla-prestamo-ts:v1',0));
DO $$ BEGIN
 IF EXISTS(SELECT FROM area_ref WHERE (area_id='00000000-0000-4000-8000-000000005110' OR clave='TS-PRUEBA')
   AND (area_id<>'00000000-0000-4000-8000-000000005110' OR clave<>'TS-PRUEBA' OR modulo<>'TS' OR NOT activo)) THEN
   RAISE EXCEPTION 'Conflicto con area provisional de Trabajo Social';
 END IF;
 IF EXISTS(SELECT FROM articulo WHERE (clave='ALM-EQ-SILLA-TS' OR id=md5('almacen:ts:articulo:silla')::uuid)
   AND (id<>md5('almacen:ts:articulo:silla')::uuid OR clave<>'ALM-EQ-SILLA-TS' OR tipo<>'EQUIPO' OR unidad_medida<>'PZA' OR NOT activo)) THEN
   RAISE EXCEPTION 'Conflicto con clave de silla de prueba';
 END IF;
 IF EXISTS(SELECT FROM ubicacion WHERE (clave='INT-PRESTAMO-TS' OR id=md5('almacen:ts:ubicacion')::uuid)
   AND (id<>md5('almacen:ts:ubicacion')::uuid OR clave<>'INT-PRESTAMO-TS' OR almacen<>'CENTRAL' OR condicion<>'AMBIENTE' OR NOT activo)) THEN
   RAISE EXCEPTION 'Conflicto con ubicacion de prueba';
 END IF;
 IF EXISTS(SELECT FROM equipo_hospitalario WHERE (numero_inventario='INV-TS-PRUEBA-001' OR id=md5('almacen:ts:pieza:silla:1')::uuid)
   AND (id<>md5('almacen:ts:pieza:silla:1')::uuid OR numero_inventario<>'INV-TS-PRUEBA-001' OR articulo_id<>md5('almacen:ts:articulo:silla')::uuid)) THEN
   RAISE EXCEPTION 'Conflicto con numero de inventario de prueba';
 END IF;
END $$;
INSERT INTO area_ref(area_id,clave,nombre,modulo)
 VALUES('00000000-0000-4000-8000-000000005110','TS-PRUEBA','Trabajo Social (prueba)','TS') ON CONFLICT(area_id) DO NOTHING;
INSERT INTO articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
 SELECT md5('almacen:ts:articulo:silla')::uuid,'ALM-EQ-SILLA-TS','Silla de ruedas (prueba TS)',id,'PZA','EQUIPO'
 FROM categoria WHERE clave='EQUIPO' ON CONFLICT(id) DO NOTHING;
INSERT INTO ubicacion(id,clave,almacen,descripcion)
 VALUES(md5('almacen:ts:ubicacion')::uuid,'INT-PRESTAMO-TS','CENTRAL','Prueba ficticia de prestamo domiciliario') ON CONFLICT(id) DO NOTHING;
INSERT INTO equipo_hospitalario(id,articulo_id,numero_inventario,ubicacion_id)
 VALUES(md5('almacen:ts:pieza:silla:1')::uuid,md5('almacen:ts:articulo:silla')::uuid,'INV-TS-PRUEBA-001',md5('almacen:ts:ubicacion')::uuid)
 ON CONFLICT(id) DO NOTHING;
COMMIT;
