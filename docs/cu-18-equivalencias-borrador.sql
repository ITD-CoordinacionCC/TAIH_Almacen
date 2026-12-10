BEGIN;

-- Catalogo administrado por Almacen. Las cantidades se comparan en unidades base.
CREATE TABLE almacen.equivalencia_insumo (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    articulo_original_id uuid NOT NULL REFERENCES almacen.articulo(id),
    presentacion_sustituta_id uuid NOT NULL REFERENCES almacen.presentacion_articulo(id),
    unidades_originales_por_presentacion numeric(14,4) NOT NULL
        CHECK (unidades_originales_por_presentacion > 0),
    requiere_dictamen boolean NOT NULL,
    vigente_desde timestamptz NOT NULL DEFAULT now(),
    vigente_hasta timestamptz,
    aprobado_por uuid NOT NULL,
    CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde)
);

CREATE INDEX ix_equivalencia_insumo_original
    ON almacen.equivalencia_insumo (articulo_original_id, presentacion_sustituta_id, vigente_desde);

CREATE TABLE almacen.propuesta_sustitucion (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    partida_id uuid NOT NULL REFERENCES almacen.requisicion_detalle(id),
    equivalencia_id uuid NOT NULL REFERENCES almacen.equivalencia_insumo(id),
    cantidad_presentaciones numeric(12,2) NOT NULL CHECK (cantidad_presentaciones > 0),
    cantidad_original_equivalente numeric(12,2) NOT NULL CHECK (cantidad_original_equivalente > 0),
    requiere_dictamen boolean NOT NULL,
    propuesta_por uuid NOT NULL,
    propuesta_en timestamptz NOT NULL DEFAULT now(),
    conformidad_area boolean,
    conformidad_por uuid,
    conformidad_en timestamptz,
    motivo_area text,
    dictamen boolean,
    dictamen_por uuid,
    dictamen_en timestamptz,
    motivo_dictamen text,
    CHECK ((conformidad_area IS NULL AND conformidad_por IS NULL AND conformidad_en IS NULL)
        OR (conformidad_area IS NOT NULL AND conformidad_por IS NOT NULL AND conformidad_en IS NOT NULL)),
    CHECK ((dictamen IS NULL AND dictamen_por IS NULL AND dictamen_en IS NULL)
        OR (dictamen IS NOT NULL AND dictamen_por IS NOT NULL AND dictamen_en IS NOT NULL
            AND requiere_dictamen AND conformidad_area IS TRUE)),
    CHECK (conformidad_area IS DISTINCT FROM false OR COALESCE(length(btrim(motivo_area)), 0) > 0),
    CHECK (dictamen IS DISTINCT FROM false OR COALESCE(length(btrim(motivo_dictamen)), 0) > 0)
);

CREATE INDEX ix_propuesta_sustitucion_partida ON almacen.propuesta_sustitucion (partida_id);

COMMIT;