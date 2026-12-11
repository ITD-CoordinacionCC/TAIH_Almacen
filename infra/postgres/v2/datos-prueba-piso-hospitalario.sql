-- Solo integracion/pruebas. UUID provisional acordado con Piso Hospitalario.
BEGIN;
DO $$ BEGIN
    IF EXISTS (
        SELECT FROM almacen.area_ref
        WHERE (area_id='d0f089bf-a9c4-4d96-83b6-87279a7ce151' OR clave IN ('PH-PRUEBA','PISO-HOS'))
          AND (area_id<>'d0f089bf-a9c4-4d96-83b6-87279a7ce151'
               OR clave NOT IN ('PH-PRUEBA','PISO-HOS') OR modulo NOT IN ('PH','HOS') OR NOT activo)
    ) THEN
        RAISE EXCEPTION 'Conflicto con el area provisional de Piso Hospitalario';
    END IF;
END $$;
INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo)
VALUES('d0f089bf-a9c4-4d96-83b6-87279a7ce151','PISO-HOS','Piso Hospitalario (prueba)','HOS')
ON CONFLICT(area_id) DO UPDATE SET clave='PISO-HOS',modulo='HOS';
COMMIT;
