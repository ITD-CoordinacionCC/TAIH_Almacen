BEGIN;

CREATE TABLE almacen.reporte_mantenimiento (
    folio varchar(40) PRIMARY KEY,
    area_id uuid NOT NULL REFERENCES almacen.area_ref(area_id),
    folio_referencia varchar(80) NOT NULL,
    datos jsonb NOT NULL,
    estado varchar(10) NOT NULL DEFAULT 'ABIERTO',
    equipo_disponible boolean,
    resolucion varchar(2000),
    creado_en timestamptz NOT NULL DEFAULT now(),
    cerrado_en timestamptz,
    cerrado_por uuid,
    UNIQUE (area_id, folio_referencia),
    CHECK (
        (estado='ABIERTO' AND equipo_disponible IS NULL AND resolucion IS NULL
            AND cerrado_en IS NULL AND cerrado_por IS NULL) OR
        (estado='CERRADO' AND equipo_disponible IS NOT NULL AND resolucion IS NOT NULL
            AND cerrado_en IS NOT NULL AND cerrado_por IS NOT NULL)
    )
);

GRANT SELECT, INSERT, UPDATE ON almacen.reporte_mantenimiento TO almacen_escritor;

COMMIT;
