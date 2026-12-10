BEGIN;

ALTER TABLE almacen.requisicion_detalle
    ADD COLUMN clave_presentacion_solicitada varchar(30),
    ADD COLUMN empaques_solicitados numeric(12,0),
    ADD COLUMN unidades_por_empaque_solicitado numeric(12,2),
    ADD CONSTRAINT ck_presentacion_solicitada CHECK (
        (clave_presentacion_solicitada IS NULL AND empaques_solicitados IS NULL
            AND unidades_por_empaque_solicitado IS NULL)
        OR (clave_presentacion_solicitada IS NOT NULL AND empaques_solicitados IS NOT NULL
            AND unidades_por_empaque_solicitado IS NOT NULL
            AND empaques_solicitados > 0 AND unidades_por_empaque_solicitado > 0
            AND cantidad_solicitada = empaques_solicitados * unidades_por_empaque_solicitado)
    );

COMMIT;