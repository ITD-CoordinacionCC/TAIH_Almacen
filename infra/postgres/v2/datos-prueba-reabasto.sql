-- Para una base de demostración. Con -v clave_demo=... se puede abrir otro ejercicio.
\if :{?clave_demo}
\else
\set clave_demo DEMO-REA-GASA
\endif
BEGIN;
INSERT INTO almacen.proveedor(id,razon_social)
VALUES(md5('reabasto-demo:proveedor')::uuid,'Proveedor de reabasto de prueba') ON CONFLICT(id) DO NOTHING;
INSERT INTO almacen.ubicacion(id,clave,almacen,descripcion)
VALUES(md5('reabasto-demo:ubicacion')::uuid,'REA-PRUEBA','CENTRAL','Recepción de reabasto de prueba')
ON CONFLICT(id) DO NOTHING;
INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,punto_reorden,stock_maximo)
SELECT md5('reabasto-demo:'||:'clave_demo')::uuid,:'clave_demo','Gasa de reabasto de prueba',id,'PZA',10,20
FROM almacen.categoria WHERE clave='CURACION'
ON CONFLICT(id) DO NOTHING;
INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad)
VALUES(md5('reabasto-demo:'||:'clave_demo')::uuid,md5('reabasto-demo:ubicacion')::uuid,8)
ON CONFLICT DO NOTHING;
INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,punto_reorden,stock_maximo)
SELECT md5('reabasto-demo:'||:'clave_demo'||'-2')::uuid,:'clave_demo'||'-2','Segundo material de reabasto de prueba',id,'PZA',10,20
FROM almacen.categoria WHERE clave='CURACION' ON CONFLICT(id) DO NOTHING;
INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad)
VALUES(md5('reabasto-demo:'||:'clave_demo'||'-2')::uuid,md5('reabasto-demo:ubicacion')::uuid,8)
ON CONFLICT DO NOTHING;
COMMIT;
