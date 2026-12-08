CREATE SCHEMA almacen;
CREATE TABLE almacen.existencia (
    unidad text NOT NULL,
    almacen text NOT NULL,
    clave text NOT NULL,
    lote text,
    ubicacion text NOT NULL,
    fisico numeric(18,3) NOT NULL,
    reservado numeric(18,3) NOT NULL CHECK (reservado >= 0),
    no_surtible numeric(18,3) NOT NULL CHECK (no_surtible >= 0),
    CHECK (fisico >= reservado + no_surtible),
    UNIQUE NULLS NOT DISTINCT (unidad, almacen, clave, ubicacion, lote)
);
