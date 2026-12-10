BEGIN;

INSERT INTO almacen.area_ref(area_id, clave, nombre, modulo, activo)
VALUES ('00000000-0000-4000-8000-000000005109', 'FAR-CENTRAL', 'Farmacia Central', 'FARMACIA', true)
ON CONFLICT (area_id) DO NOTHING;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM almacen.area_ref
        WHERE area_id = '00000000-0000-4000-8000-000000005109'
          AND clave = 'FAR-CENTRAL' AND modulo = 'FARMACIA' AND activo
    ) THEN
        RAISE EXCEPTION 'El UUID de Farmacia Central ya tiene una configuracion distinta';
    END IF;
    IF EXISTS (
        SELECT 1 FROM almacen.area_ref
        WHERE clave = 'FAR-CENTRAL' AND area_id <> '00000000-0000-4000-8000-000000005109'
    ) THEN
        RAISE EXCEPTION 'La clave FAR-CENTRAL ya pertenece a otra area';
    END IF;
END $$;

COMMIT;