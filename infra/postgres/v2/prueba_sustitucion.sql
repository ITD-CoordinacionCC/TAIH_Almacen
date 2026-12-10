BEGIN;
SET LOCAL search_path=almacen,public;

INSERT INTO articulo(id,clave,nombre,categoria_id,unidad_medida)
SELECT x.id,x.clave,x.clave,c.id,'PZA'
FROM (VALUES ('18000000-0000-0000-0000-000000000001'::uuid,'CU18-ORIG'),
             ('18000000-0000-0000-0000-000000000002'::uuid,'CU18-SUST')) x(id,clave)
CROSS JOIN (SELECT id FROM categoria LIMIT 1) c;
INSERT INTO ubicacion(id,clave,almacen) VALUES ('18000000-0000-0000-0000-000000000003','CU18-UBI','CENTRAL');
INSERT INTO existencia(id,articulo_id,ubicacion_id,cantidad)
VALUES ('18000000-0000-0000-0000-000000000004','18000000-0000-0000-0000-000000000002','18000000-0000-0000-0000-000000000003',10);
INSERT INTO presentacion_articulo(id,articulo_id,clave,unidades_base)
VALUES ('18000000-0000-0000-0000-000000000005','18000000-0000-0000-0000-000000000002','CU18-CAJA',3);
INSERT INTO equivalencia_insumo(id,articulo_original_id,presentacion_sustituta_id,
    unidades_originales_por_presentacion,requiere_dictamen,aprobado_por)
VALUES ('18000000-0000-0000-0000-000000000006','18000000-0000-0000-0000-000000000001',
    '18000000-0000-0000-0000-000000000005',2,true,gen_random_uuid());
INSERT INTO requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado)
VALUES ('18000000-0000-0000-0000-000000000007','CU18-REQ',gen_random_uuid(),'QX',gen_random_uuid(),'AUTORIZADA');
INSERT INTO requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada)
VALUES ('18000000-0000-0000-0000-000000000008','18000000-0000-0000-0000-000000000007',
        '18000000-0000-0000-0000-000000000001',5,5);

SET LOCAL ROLE almacen_escritor;
DO $test$
DECLARE
    actor uuid := gen_random_uuid();
    operacion uuid := gen_random_uuid();
    existencia_prueba uuid := '18000000-0000-0000-0000-000000000004';
    equivalencia uuid := '18000000-0000-0000-0000-000000000006';
    partida uuid := '18000000-0000-0000-0000-000000000008';
    propuesta uuid;
    resultado jsonb;
BEGIN
    propuesta := proponer_sustitucion(partida,equivalencia,2,actor);
    IF decidir_sustitucion(propuesta,actor,'AREA',false,'Correo de prueba','Rechazada por el area') <> 'RECHAZADA' THEN
        RAISE EXCEPTION 'No se registro el rechazo';
    END IF;
    propuesta := proponer_sustitucion(partida,equivalencia,2,actor);
    IF decidir_sustitucion(propuesta,actor,'AREA',true,'Correo de prueba',NULL) <> 'PENDIENTE_DE_VALIDACION' THEN
        RAISE EXCEPTION 'Debe quedar pendiente de dictamen';
    END IF;
    BEGIN
        PERFORM surtir_sustitucion(propuesta,operacion,existencia_prueba,actor);
        RAISE EXCEPTION 'Permitio el despacho sin dictamen';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE 'La sustitucion requiere%' THEN RAISE; END IF;
    END;
    IF decidir_sustitucion(propuesta,actor,'DICTAMEN',true,'Acta de prueba',NULL) <> 'AUTORIZADA' THEN
        RAISE EXCEPTION 'El dictamen no autorizo';
    END IF;
    resultado := surtir_sustitucion(propuesta,operacion,existencia_prueba,actor);
    IF resultado IS NULL OR resultado ->> 'claveOriginal' <> 'CU18-ORIG' OR
       resultado ->> 'claveSustituta' <> 'CU18-SUST' OR
       resultado IS DISTINCT FROM surtir_sustitucion(propuesta,operacion,existencia_prueba,actor)
       OR (SELECT cantidad FROM almacen.existencia WHERE id=existencia_prueba) <> 4
       OR (SELECT cantidad_surtida FROM almacen.requisicion_detalle WHERE id=partida) <> 4
       OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=operacion) <> 1 THEN
        RAISE EXCEPTION 'Saldo, comprobante o reintento incorrectos';
    END IF;
END $test$;
ROLLBACK;