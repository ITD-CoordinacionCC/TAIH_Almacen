-- Contrato y datos de conexion: docs/contrato-datos-prueba-integracion.md.
-- Los UUID que se cargan aqui son provisionales; confirmar los oficiales antes del alta definitiva.
-- Usuarios JWT, permisos, URLs de receptores y acuses reales se coordinan fuera de esta carga.
-- Datos ficticios para PostgreSQL v2. Ejecutar en la base de integración con un administrador.
-- No cambia de base. Las claves de ejemplo deben verificarse antes de compartirlas.
BEGIN;
SET LOCAL search_path = almacen, pg_catalog;
SELECT pg_advisory_xact_lock(hashtextextended('almacen:semilla-integracion:v1',0));

CREATE TEMP TABLE semilla_area (
    id uuid PRIMARY KEY, clave text, nombre text, modulo text
) ON COMMIT DROP;
INSERT INTO semilla_area VALUES
 ('00000000-0000-4000-8000-000000005109','FAR-CENTRAL','Farmacia Central','FARMACIA'),
 ('d522db41-1990-42c5-8553-699910a5db0d','BS','Banco de Sangre','BS'),
 ('a996c0a7-cef4-4540-a59a-653a49bf41fd','URG','Urgencias','URG');

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM semilla_area s JOIN area_ref a ON a.area_id=s.id OR a.clave=s.clave
        WHERE a.area_id<>s.id OR a.clave<>s.clave OR a.modulo<>s.modulo OR NOT a.activo
    ) THEN
        RAISE EXCEPTION 'Un area de prueba coincide con otra configuracion. Revisar antes de cargar.';
    END IF;
END $$;
INSERT INTO area_ref(area_id,clave,nombre,modulo,activo)
SELECT id,clave,nombre,modulo,true FROM semilla_area ON CONFLICT (area_id) DO NOTHING;

INSERT INTO categoria(clave,nombre) VALUES ('INSTRUMENTAL','Instrumental')
ON CONFLICT (clave) DO NOTHING;
INSERT INTO ubicacion(clave,almacen,descripcion)
VALUES ('INT-PRUEBAS-01','CENTRAL','Datos ficticios para la integracion')
ON CONFLICT (clave) DO NOTHING;

CREATE TEMP TABLE semilla_articulo (
    clave text PRIMARY KEY, nombre text, categoria text, tipo text, cantidad numeric,
    lote text, presentacion text, unidades_por_empaque numeric
) ON COMMIT DROP;
INSERT INTO semilla_articulo VALUES
 ('010000104200','Metformina 850 mg (prueba)','MEDICAMENTO','MEDICAMENTO',45,'INT-FAR-001','CAJA-30',30),
 ('BOL-RECOL-450','Bolsa simple 450 mL con equipo (prueba)','CURACION','CONSUMIBLE',20,'INT-BS-001','PIEZA',1),
 ('GAS-EST-10X10','Gasa esteril 10 x 10 cm (prueba)','CURACION','CONSUMIBLE',30,'INT-URG-001','PIEZA',1),
 ('ALM-SET-LAPA-01','Set de laparoscopia (prueba)','INSTRUMENTAL','CONSUMIBLE',1,NULL,'PIEZA',1),
 ('ALM-EQ-MESA','Mesa quirurgica (prueba)','EQUIPO','EQUIPO',0,NULL,NULL,NULL);

INSERT INTO articulo(id,clave,nombre,categoria_id,unidad_medida,tipo,controla_lote,controla_caducidad)
SELECT md5('almacen:int:articulo:'||s.clave)::uuid,s.clave,s.nombre,c.id,'PZA',s.tipo,
       s.lote IS NOT NULL,s.lote IS NOT NULL
FROM semilla_articulo s JOIN categoria c ON c.clave=s.categoria
ON CONFLICT (clave) DO NOTHING;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM ubicacion WHERE clave='INT-PRUEBAS-01' AND almacen='CENTRAL'
            AND activo AND descripcion='Datos ficticios para la integracion'
    ) OR EXISTS (
        SELECT 1 FROM semilla_articulo s
        LEFT JOIN articulo a ON a.clave=s.clave
        WHERE a.id IS DISTINCT FROM md5('almacen:int:articulo:'||s.clave)::uuid
            OR NOT a.activo OR a.tipo<>s.tipo OR a.unidad_medida<>'PZA'
    ) THEN
        RAISE EXCEPTION 'Una clave de prueba ya existe con otro origen o configuracion. No se modificaron sus datos.';
    END IF;
END $$;

INSERT INTO presentacion_articulo(articulo_id,clave,unidades_base)
SELECT a.id,s.presentacion,s.unidades_por_empaque
FROM semilla_articulo s JOIN articulo a USING (clave)
WHERE s.presentacion IS NOT NULL
ON CONFLICT (articulo_id,clave) DO NOTHING;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM semilla_articulo s JOIN articulo a USING (clave)
        JOIN presentacion_articulo p ON p.articulo_id=a.id AND p.clave=s.presentacion
        WHERE p.unidades_base<>s.unidades_por_empaque
    ) THEN
        RAISE EXCEPTION 'Una presentacion de prueba ya tiene otra equivalencia. Revisar antes de cargar.';
    END IF;
END $$;

INSERT INTO lote(articulo_id,lote,caducidad)
SELECT a.id,s.lote,CURRENT_DATE+365
FROM semilla_articulo s JOIN articulo a USING (clave)
WHERE s.lote IS NOT NULL
ON CONFLICT (articulo_id,lote) DO NOTHING;

WITH nuevas AS (
    INSERT INTO existencia(articulo_id,lote_id,ubicacion_id,cantidad)
    SELECT a.id,l.id,u.id,s.cantidad
    FROM semilla_articulo s JOIN articulo a USING (clave)
    JOIN ubicacion u ON u.clave='INT-PRUEBAS-01'
    LEFT JOIN lote l ON l.articulo_id=a.id AND l.lote=s.lote
    WHERE s.cantidad>0 AND NOT EXISTS (
        SELECT 1 FROM movimiento m
        WHERE m.id_operacion=md5('almacen:int:apertura:'||s.clave)::uuid
    )
    ON CONFLICT ON CONSTRAINT ux_existencia DO NOTHING
    RETURNING id,articulo_id,lote_id,ubicacion_id,cantidad
)
INSERT INTO movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,
                       referencia_tipo,referencia_id,usuario_id,id_operacion)
SELECT 'ENTRADA',n.articulo_id,n.lote_id,n.ubicacion_id,n.cantidad,n.cantidad,
       'DATOS_PRUEBA',n.id,md5('almacen:int:operador')::uuid,md5('almacen:int:apertura:'||a.clave)::uuid
FROM nuevas n JOIN articulo a ON a.id=n.articulo_id;

INSERT INTO equipo_hospitalario(articulo_id,numero_inventario,ubicacion_id)
SELECT a.id,'INV-ALM-000001',u.id
FROM articulo a CROSS JOIN ubicacion u
WHERE a.clave='ALM-EQ-MESA' AND u.clave='INT-PRUEBAS-01'
ON CONFLICT (numero_inventario) DO NOTHING;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM equipo_hospitalario e JOIN articulo a ON a.id=e.articulo_id
        WHERE e.numero_inventario='INV-ALM-000001' AND a.clave='ALM-EQ-MESA'
    ) THEN
        RAISE EXCEPTION 'El numero de inventario de ejemplo ya esta asignado a otro equipo.';
    END IF;
END $$;

SELECT s.clave,a.unidad_medida,s.presentacion,p.unidades_base,l.lote,l.caducidad
FROM semilla_articulo s JOIN articulo a USING (clave)
LEFT JOIN presentacion_articulo p ON p.articulo_id=a.id AND p.clave=s.presentacion
LEFT JOIN lote l ON l.articulo_id=a.id AND l.lote=s.lote
ORDER BY s.clave;
COMMIT;