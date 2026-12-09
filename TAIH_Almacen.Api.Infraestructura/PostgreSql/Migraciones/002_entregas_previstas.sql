BEGIN;

CREATE TABLE almacen.categoria (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    clave varchar(20) NOT NULL UNIQUE,
    nombre varchar(100) NOT NULL,
    categoria_padre_id uuid REFERENCES almacen.categoria(id),
    activo boolean NOT NULL DEFAULT true
);
CREATE TABLE almacen.unidad_medida (
    clave varchar(10) PRIMARY KEY,
    nombre varchar(40) NOT NULL
);
CREATE TABLE almacen.articulo (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    clave varchar(30) NOT NULL UNIQUE,
    nombre varchar(200) NOT NULL,
    descripcion text,
    categoria_id uuid NOT NULL REFERENCES almacen.categoria(id),
    unidad_medida varchar(10) NOT NULL REFERENCES almacen.unidad_medida(clave),
    controla_lote boolean NOT NULL DEFAULT false,
    controla_caducidad boolean NOT NULL DEFAULT false,
    condicion_almacenamiento varchar(15) NOT NULL DEFAULT 'AMBIENTE' CHECK (condicion_almacenamiento IN ('AMBIENTE','REFRIGERADO','CONTROLADO','INFLAMABLE')),
    stock_minimo numeric(12,2) NOT NULL DEFAULT 0 CHECK (stock_minimo >= 0),
    punto_reorden numeric(12,2) NOT NULL DEFAULT 0,
    stock_maximo numeric(12,2),
    activo boolean NOT NULL DEFAULT true,
    tipo varchar(20) NOT NULL DEFAULT 'CONSUMIBLE' CHECK (tipo IN ('CONSUMIBLE','MEDICAMENTO','EQUIPO')),
    medicamento_id uuid UNIQUE,
    CONSTRAINT ck_caducidad_lote CHECK (NOT controla_caducidad OR controla_lote),
    CONSTRAINT ck_niveles CHECK (punto_reorden >= stock_minimo AND (stock_maximo IS NULL OR stock_maximo >= punto_reorden)),
    CHECK (medicamento_id IS NULL OR tipo = 'MEDICAMENTO')
);
CREATE INDEX ix_articulo_nombre ON almacen.articulo (lower(nombre));
CREATE TABLE almacen.proveedor (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    rfc varchar(13) UNIQUE,
    razon_social varchar(200) NOT NULL,
    contacto varchar(150),
    telefono varchar(20),
    email varchar(150),
    activo boolean NOT NULL DEFAULT true
);
CREATE TABLE almacen.entrega_prevista (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    referencia varchar(60) UNIQUE NOT NULL,
    proveedor_id uuid REFERENCES almacen.proveedor(id),
    prevista_para timestamptz NOT NULL,
    estado text NOT NULL DEFAULT 'PENDIENTE' CHECK (estado IN ('PENDIENTE','PARCIAL','RECIBIDA','CANCELADA'))
);
CREATE TABLE almacen.entrega_prevista_detalle (
    entrega_id uuid REFERENCES almacen.entrega_prevista(id),
    articulo_id uuid REFERENCES almacen.articulo(id),
    cantidad numeric(12,2) NOT NULL CHECK (cantidad > 0),
    PRIMARY KEY (entrega_id, articulo_id)
);

COMMIT;
