-- ALMACEN HOSPITALARIO ISSSTE | propuesta v2 | PostgreSQL 15+ / psql
-- Ejecutar en una instancia de desarrollo donde hsp_almacen NO exista.
-- No elimina ni modifica otras bases. No es una migracion de datos existentes.
\set ON_ERROR_STOP on
CREATE DATABASE hsp_almacen;
\connect hsp_almacen
BEGIN;
CREATE SCHEMA almacen;
SET search_path TO almacen, public;

CREATE TABLE categoria (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    clave           varchar(20) NOT NULL UNIQUE,
    nombre          varchar(100) NOT NULL,          -- MATERIAL_CURACION, PAPELERIA, LIMPIEZA, EQUIPO, ROPA, REACTIVOS...
    categoria_padre_id uuid REFERENCES categoria(id),
    activo          boolean NOT NULL DEFAULT true
);

CREATE TABLE unidad_medida (
    clave           varchar(10) PRIMARY KEY,        -- PZA, CAJA, PAQ, LT, KG, ROLLO
    nombre          varchar(40) NOT NULL
);

CREATE TABLE articulo (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    clave               varchar(30) NOT NULL UNIQUE,
    nombre              varchar(200) NOT NULL,
    descripcion         text,
    categoria_id        uuid NOT NULL REFERENCES categoria(id),
    unidad_medida       varchar(10) NOT NULL REFERENCES unidad_medida(clave),
    controla_lote       boolean NOT NULL DEFAULT false,
    controla_caducidad  boolean NOT NULL DEFAULT false,
    condicion_almacenamiento varchar(15) NOT NULL DEFAULT 'AMBIENTE' CHECK (condicion_almacenamiento IN ('AMBIENTE','REFRIGERADO','CONTROLADO','INFLAMABLE')),
    stock_minimo        numeric(12,2) NOT NULL DEFAULT 0 CHECK (stock_minimo >= 0),
    punto_reorden       numeric(12,2) NOT NULL DEFAULT 0,
    stock_maximo        numeric(12,2),
    activo              boolean NOT NULL DEFAULT true,
    CONSTRAINT ck_caducidad_lote CHECK (NOT controla_caducidad OR controla_lote),
    CONSTRAINT ck_niveles CHECK (punto_reorden >= stock_minimo AND (stock_maximo IS NULL OR stock_maximo >= punto_reorden))
);
CREATE INDEX ix_articulo_nombre ON articulo (lower(nombre));

CREATE TABLE proveedor (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    rfc             varchar(13) UNIQUE,
    razon_social    varchar(200) NOT NULL,
    contacto        varchar(150),
    telefono        varchar(20),
    email           varchar(150),
    activo          boolean NOT NULL DEFAULT true
);

CREATE TABLE ubicacion (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    almacen         varchar(20) NOT NULL CHECK (almacen IN ('CENTRAL','SUBALMACEN')),
    area_id         uuid,                              -- para sub-almacenes de área (area_ref)
    clave           varchar(30) NOT NULL UNIQUE,       -- A-01-03 (pasillo-anaquel-nivel)
    descripcion     varchar(150),
    condicion       varchar(15) NOT NULL DEFAULT 'AMBIENTE' CHECK (condicion IN ('AMBIENTE','REFRIGERADO','CONTROLADO','INFLAMABLE')),
    activo          boolean NOT NULL DEFAULT true
);

CREATE TABLE lote (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote            varchar(40) NOT NULL,
    caducidad       date,
    fabricante      varchar(150),
    UNIQUE (articulo_id, lote)
);

CREATE TABLE existencia (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),          -- NULL para artículos sin control de lote
    ubicacion_id    uuid NOT NULL REFERENCES ubicacion(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad >= 0),
    version         integer NOT NULL DEFAULT 1,
    actualizado_en  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ux_existencia UNIQUE NULLS NOT DISTINCT (articulo_id, lote_id, ubicacion_id)
);

CREATE TABLE recepcion (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio               varchar(20) NOT NULL UNIQUE,
    proveedor_id        uuid REFERENCES proveedor(id),
    documento_proveedor varchar(60),                   -- número de remisión (sin importes)
    orden_referencia    varchar(60),                   -- referencia a la orden de compra externa
    recibido_por        uuid NOT NULL,
    recibido_en         timestamptz NOT NULL DEFAULT now(),
    estado              varchar(18) NOT NULL DEFAULT 'EN_VERIFICACION' CHECK (estado IN ('EN_VERIFICACION','ACEPTADA','ACEPTADA_PARCIAL','RECHAZADA')),
    observaciones       text
);

CREATE TABLE recepcion_detalle (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    recepcion_id        uuid NOT NULL REFERENCES recepcion(id),
    articulo_id         uuid NOT NULL REFERENCES articulo(id),
    lote                varchar(40),
    caducidad           date,
    cantidad_esperada   numeric(12,2),
    cantidad_recibida   numeric(12,2) NOT NULL CHECK (cantidad_recibida >= 0),
    cantidad_aceptada   numeric(12,2) NOT NULL CHECK (cantidad_aceptada >= 0),
    condicion           varchar(30) NOT NULL CHECK (condicion IN ('CORRECTA','DANADA','CADUCIDAD_CORTA','NO_CONFORME','DOCUMENTACION_INCOMPLETA')),
    ubicacion_destino_id uuid REFERENCES ubicacion(id),
    observaciones       varchar(300),
    CONSTRAINT ck_aceptada CHECK (cantidad_aceptada <= cantidad_recibida)
);

CREATE TABLE requisicion_interna (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio               varchar(20) NOT NULL UNIQUE,
    area_solicitante_id uuid NOT NULL,                 -- area_ref
    modulo_origen       varchar(10) NOT NULL,
    solicitado_por      uuid NOT NULL,
    solicitado_en       timestamptz NOT NULL DEFAULT now(),
    prioridad           varchar(8) NOT NULL DEFAULT 'NORMAL' CHECK (prioridad IN ('NORMAL','URGENTE')),
    estado              varchar(18) NOT NULL DEFAULT 'SOLICITADA' CHECK (estado IN ('SOLICITADA','AUTORIZADA','EN_SURTIDO','SURTIDA','SURTIDA_PARCIAL','RECIBIDA','RECHAZADA','CANCELADA')),
    autorizado_por      uuid,
    autorizado_en       timestamptz,
    motivo_rechazo      text,
    CONSTRAINT ck_autoriza_distinto CHECK (autorizado_por IS NULL OR autorizado_por <> solicitado_por)
);
CREATE INDEX ix_requisicion_pend ON requisicion_interna (estado, prioridad, solicitado_en) WHERE estado IN ('SOLICITADA','AUTORIZADA','EN_SURTIDO');

CREATE TABLE requisicion_detalle (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    requisicion_id      uuid NOT NULL REFERENCES requisicion_interna(id),
    articulo_id         uuid NOT NULL REFERENCES articulo(id),
    cantidad_solicitada numeric(12,2) NOT NULL CHECK (cantidad_solicitada > 0),
    cantidad_autorizada numeric(12,2) CHECK (cantidad_autorizada >= 0),
    cantidad_surtida    numeric(12,2) NOT NULL DEFAULT 0 CHECK (cantidad_surtida >= 0),
    UNIQUE (requisicion_id, articulo_id)
);

CREATE TABLE salida (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio               varchar(20) NOT NULL UNIQUE,
    tipo                varchar(25) NOT NULL CHECK (tipo IN ('SURTIMIENTO','TRASPASO_SUBALMACEN','DEVOLUCION_PROVEEDOR','MERMA')),
    requisicion_id      uuid REFERENCES requisicion_interna(id),
    area_destino_id     uuid,
    entregado_por       uuid NOT NULL,
    recibido_por        uuid,
    salida_en           timestamptz NOT NULL DEFAULT now(),
    recibido_en         timestamptz,
    CONSTRAINT ck_surtimiento_req CHECK (tipo <> 'SURTIMIENTO' OR requisicion_id IS NOT NULL)
);

CREATE TABLE salida_detalle (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    salida_id       uuid NOT NULL REFERENCES salida(id),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    ubicacion_id    uuid NOT NULL REFERENCES ubicacion(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad > 0)
);

CREATE TABLE movimiento (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo            varchar(20) NOT NULL CHECK (tipo IN ('ENTRADA','SALIDA','DEVOLUCION_AREA','AJUSTE_POSITIVO','AJUSTE_NEGATIVO','MERMA','TRASPASO_ENTRADA','TRASPASO_SALIDA')),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    ubicacion_id    uuid NOT NULL REFERENCES ubicacion(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad > 0),
    saldo_resultante numeric(12,2) NOT NULL CHECK (saldo_resultante >= 0),
    referencia_tipo varchar(25) NOT NULL,              -- RECEPCION, SALIDA, CONTEO, MERMA, DEVOLUCION
    referencia_id   uuid NOT NULL,
    usuario_id      uuid NOT NULL,
    ocurrido_en     timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_movimiento_articulo ON movimiento (articulo_id, ocurrido_en DESC);

CREATE TABLE devolucion_area (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    area_id         uuid NOT NULL,
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad > 0),
    motivo          varchar(200) NOT NULL,
    reintegrable    boolean NOT NULL,
    recibido_por    uuid NOT NULL,
    recibido_en     timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE conteo_fisico (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio           varchar(20) NOT NULL UNIQUE,
    tipo            varchar(12) NOT NULL CHECK (tipo IN ('GENERAL','CICLICO','SELECTIVO')),
    programado_para date NOT NULL,
    iniciado_en     timestamptz,
    cerrado_en      timestamptz,
    responsable_id  uuid NOT NULL,
    estado          varchar(12) NOT NULL DEFAULT 'PROGRAMADO' CHECK (estado IN ('PROGRAMADO','EN_CONTEO','EN_REVISION','CERRADO','CANCELADO'))
);

CREATE TABLE conteo_detalle (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    conteo_id       uuid NOT NULL REFERENCES conteo_fisico(id),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    ubicacion_id    uuid NOT NULL REFERENCES ubicacion(id),
    cantidad_sistema numeric(12,2) NOT NULL,
    cantidad_contada numeric(12,2),
    diferencia      numeric(12,2) GENERATED ALWAYS AS (cantidad_contada - cantidad_sistema) STORED,
    justificacion   varchar(300),
    ajuste_autorizado_por uuid,
    ajuste_aplicado boolean NOT NULL DEFAULT false,
    CONSTRAINT ux_conteo_item UNIQUE NULLS NOT DISTINCT (conteo_id, articulo_id, lote_id, ubicacion_id)
);

CREATE TABLE merma (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio           varchar(20) NOT NULL UNIQUE,
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    ubicacion_id    uuid NOT NULL REFERENCES ubicacion(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad > 0),
    motivo          varchar(20) NOT NULL CHECK (motivo IN ('CADUCIDAD','DANO','EXTRAVIO','CONTAMINACION','OBSOLESCENCIA','OTRO')),
    descripcion     varchar(300),
    reportado_por   uuid NOT NULL,
    autorizado_por  uuid,
    disposicion_final varchar(25) CHECK (disposicion_final IN ('RPBI','RESIDUO_MUNICIPAL','DEVOLUCION_PROVEEDOR','DESTRUCCION','RECICLAJE')),
    registrado_en   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_merma_autoriza CHECK (autorizado_por IS NULL OR autorizado_por <> reportado_por)
);

CREATE TABLE alerta_inventario (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    lote_id         uuid REFERENCES lote(id),
    tipo            varchar(20) NOT NULL CHECK (tipo IN ('STOCK_MINIMO','PUNTO_REORDEN','PROXIMO_CADUCAR','CADUCADO')),
    detalle         varchar(300),
    generada_en     timestamptz NOT NULL DEFAULT now(),
    atendida_en     timestamptz,
    atendida_por    uuid
);
CREATE INDEX ix_alerta_abierta ON alerta_inventario (tipo) WHERE atendida_en IS NULL;

CREATE TABLE requisicion_compra (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    folio           varchar(20) NOT NULL UNIQUE,
    origen          varchar(15) NOT NULL CHECK (origen IN ('PUNTO_REORDEN','MANUAL')),
    generada_por    uuid,
    generada_en     timestamptz NOT NULL DEFAULT now(),
    estado          varchar(15) NOT NULL DEFAULT 'GENERADA' CHECK (estado IN ('GENERADA','ENVIADA_COMPRAS','ATENDIDA','CANCELADA'))
);

CREATE TABLE requisicion_compra_detalle (
    requisicion_id  uuid NOT NULL REFERENCES requisicion_compra(id),
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    cantidad_sugerida numeric(12,2) NOT NULL CHECK (cantidad_sugerida > 0),
    justificacion   varchar(200),
    PRIMARY KEY (requisicion_id, articulo_id)
);

CREATE TABLE consumo_reportado (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    id_evento       uuid NOT NULL UNIQUE,              -- evento de origen (urgencias/quirófano/imagen/banco)
    modulo_origen   varchar(10) NOT NULL,
    area_id         uuid,
    articulo_id     uuid NOT NULL REFERENCES articulo(id),
    cantidad        numeric(12,2) NOT NULL CHECK (cantidad > 0),
    ocurrido_en     timestamptz NOT NULL
);

-- Réplica de lectura del personal (dueño: Seguridad). Se alimenta de seguridad.usuario.*
CREATE TABLE personal_ref (
    usuario_id          uuid PRIMARY KEY,
    nombre_completo     varchar(250) NOT NULL,
    tipo_personal       varchar(30)  NOT NULL,
    cedula_profesional  varchar(20),
    especialidad        varchar(120),
    activo              boolean      NOT NULL DEFAULT true,
    actualizado_en      timestamptz  NOT NULL DEFAULT now()
);

-- Réplica de lectura de áreas del hospital (dueño: Seguridad). Se alimenta de seguridad.area.*
CREATE TABLE area_ref (
    area_id         uuid PRIMARY KEY,
    clave           varchar(20)  NOT NULL,
    nombre          varchar(120) NOT NULL,
    modulo          varchar(10)  NOT NULL,
    activo          boolean      NOT NULL DEFAULT true,
    actualizado_en  timestamptz  NOT NULL DEFAULT now()
);

-- Patrón Outbox / Inbox (integración por eventos)
CREATE TABLE outbox_evento (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    agregado_tipo   varchar(60)  NOT NULL,
    agregado_id     uuid         NOT NULL,
    tipo_evento     varchar(120) NOT NULL,
    version_evento  smallint     NOT NULL DEFAULT 1,
    payload         jsonb        NOT NULL,
    correlation_id  uuid,
    ocurrido_en     timestamptz  NOT NULL DEFAULT now(),
    publicado_en    timestamptz,
    intentos        integer      NOT NULL DEFAULT 0,
    ultimo_error    text
);
CREATE INDEX ix_outbox_pendiente ON outbox_evento (ocurrido_en) WHERE publicado_en IS NULL;

CREATE TABLE inbox_evento (
    id_evento       uuid PRIMARY KEY,
    tipo_evento     varchar(120) NOT NULL,
    origen          varchar(60)  NOT NULL,
    recibido_en     timestamptz  NOT NULL DEFAULT now(),
    procesado_en    timestamptz,
    error           text
);

-- Ampliación del módulo ALM. Los identificadores externos son UUID de Seguridad/Farmacia.
ALTER TABLE articulo ADD COLUMN tipo varchar(20) NOT NULL DEFAULT 'CONSUMIBLE'
 CHECK (tipo IN ('CONSUMIBLE','MEDICAMENTO','EQUIPO'));
ALTER TABLE articulo ADD COLUMN medicamento_id uuid UNIQUE;
ALTER TABLE articulo ADD CHECK (medicamento_id IS NULL OR tipo='MEDICAMENTO');
ALTER TABLE lote ADD UNIQUE (id, articulo_id);
ALTER TABLE existencia ADD FOREIGN KEY (lote_id, articulo_id) REFERENCES lote(id, articulo_id);
ALTER TABLE salida_detalle ADD FOREIGN KEY (lote_id, articulo_id) REFERENCES lote(id, articulo_id);
ALTER TABLE movimiento ADD FOREIGN KEY (lote_id, articulo_id) REFERENCES lote(id, articulo_id);
ALTER TABLE requisicion_detalle ADD CHECK (cantidad_autorizada <= cantidad_solicitada AND cantidad_surtida <= coalesce(cantidad_autorizada,0));
ALTER TABLE requisicion_interna ADD COLUMN requerida_para timestamptz, ADD COLUMN justificacion text;
ALTER TABLE recepcion ADD COLUMN origen varchar(20) NOT NULL DEFAULT 'PROVEEDOR' CHECK (origen IN ('PROVEEDOR','DONACION','CANJE','TRANSFERENCIA','SALDO_INICIAL'));
ALTER TABLE recepcion ADD CHECK (origen <> 'PROVEEDOR' OR proveedor_id IS NOT NULL);
ALTER TABLE movimiento ADD COLUMN id_operacion uuid NOT NULL DEFAULT gen_random_uuid() UNIQUE;
CREATE TABLE presentacion_articulo (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), articulo_id uuid NOT NULL REFERENCES articulo(id),
 clave varchar(30) NOT NULL, unidades_base numeric(12,2) NOT NULL CHECK(unidades_base>0), UNIQUE(articulo_id,clave));
CREATE TABLE entrega_prevista (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), referencia varchar(60) UNIQUE NOT NULL,
 proveedor_id uuid REFERENCES proveedor(id), prevista_para timestamptz NOT NULL,
 estado text NOT NULL DEFAULT 'PENDIENTE' CHECK(estado IN ('PENDIENTE','PARCIAL','RECIBIDA','CANCELADA')));
CREATE TABLE entrega_prevista_detalle (
 entrega_id uuid REFERENCES entrega_prevista(id), articulo_id uuid REFERENCES articulo(id),
 cantidad numeric(12,2) NOT NULL CHECK(cantidad>0), PRIMARY KEY(entrega_id,articulo_id));
ALTER TABLE recepcion ADD COLUMN entrega_prevista_id uuid REFERENCES entrega_prevista(id);
CREATE TABLE condicion_resguardo (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), ubicacion_id uuid NOT NULL REFERENCES ubicacion(id),
 temperatura numeric(6,2), humedad numeric(5,2) CHECK(humedad BETWEEN 0 AND 100), observacion text,
 usuario_id uuid NOT NULL, registrado_en timestamptz NOT NULL DEFAULT now());
CREATE TABLE reserva_inventario (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), requisicion_detalle_id uuid NOT NULL REFERENCES requisicion_detalle(id),
 existencia_id uuid NOT NULL REFERENCES existencia(id), cantidad numeric(12,2) NOT NULL CHECK(cantidad>0),
 estado text NOT NULL DEFAULT 'ACTIVA' CHECK(estado IN ('ACTIVA','LIBERADA','CONSUMIDA')),
 vence_en timestamptz, creado_por uuid NOT NULL, creado_en timestamptz DEFAULT now());
CREATE TABLE cuarentena (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), existencia_id uuid NOT NULL REFERENCES existencia(id),
 cantidad numeric(12,2) NOT NULL CHECK(cantidad>0), motivo text NOT NULL, registrado_por uuid NOT NULL,
 registrada_en timestamptz DEFAULT now(), resuelta_en timestamptz, resuelta_por uuid, resolucion text,
 CHECK ((resuelta_en IS NULL AND resuelta_por IS NULL AND resolucion IS NULL) OR (resuelta_en IS NOT NULL AND resuelta_por IS NOT NULL AND resolucion IS NOT NULL)));
CREATE VIEW v_existencia_disponible AS
 SELECT e.*, coalesce(r.total,0) AS reservada, coalesce(c.total,0) AS cuarentena,
 CASE WHEN NOT a.activo OR (a.controla_caducidad AND (l.caducidad IS NULL OR l.caducidad<=CURRENT_DATE)) THEN 0
 ELSE greatest(e.cantidad-coalesce(r.total,0)-coalesce(c.total,0),0) END AS disponible
 FROM existencia e JOIN articulo a ON a.id=e.articulo_id LEFT JOIN lote l ON l.id=e.lote_id
 LEFT JOIN LATERAL (SELECT sum(cantidad) total FROM reserva_inventario WHERE existencia_id=e.id AND estado='ACTIVA') r ON true
 LEFT JOIN LATERAL (SELECT sum(cantidad) total FROM cuarentena WHERE existencia_id=e.id AND resuelta_en IS NULL) c ON true;
-- Los equipos se cuentan individualmente, no en existencia de consumibles.
CREATE TABLE equipo_hospitalario (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), articulo_id uuid NOT NULL REFERENCES articulo(id),
 numero_inventario text NOT NULL UNIQUE, numero_serie text, marca text, modelo text,
 ubicacion_id uuid REFERENCES ubicacion(id), area_id uuid REFERENCES area_ref(area_id),
 estado_operativo text NOT NULL DEFAULT 'DISPONIBLE' CHECK(estado_operativo IN ('DISPONIBLE','EN_MANTENIMIENTO')),
 estado_custodia text NOT NULL DEFAULT 'ALMACEN' CHECK(estado_custodia IN ('ALMACEN','RESERVADO','ASIGNADO','BAJA')),
 bloqueado_revision boolean NOT NULL DEFAULT false, version integer NOT NULL DEFAULT 1,
 CHECK(estado_custodia <> 'ASIGNADO' OR area_id IS NOT NULL));
CREATE TABLE asignacion_equipo (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), equipo_id uuid NOT NULL REFERENCES equipo_hospitalario(id),
 area_id uuid NOT NULL REFERENCES area_ref(area_id), requisicion_id uuid REFERENCES requisicion_interna(id),
 entregado_por uuid NOT NULL, recibido_por uuid, entregado_en timestamptz DEFAULT now(), devuelto_en timestamptz,
 recibido_devolucion_por uuid, condicion_devolucion text, observacion text);
CREATE UNIQUE INDEX ux_equipo_asignado ON asignacion_equipo(equipo_id) WHERE devuelto_en IS NULL;
CREATE TABLE historial_estado_equipo (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), equipo_id uuid NOT NULL REFERENCES equipo_hospitalario(id),
 estado_anterior text NOT NULL, estado_nuevo text NOT NULL, motivo text NOT NULL,
 usuario_id uuid NOT NULL, ocurrido_en timestamptz NOT NULL DEFAULT now());
CREATE VIEW v_equipo_disponible AS SELECT * FROM equipo_hospitalario
 WHERE estado_operativo='DISPONIBLE' AND estado_custodia='ALMACEN' AND NOT bloqueado_revision;
-- Único CU de Mantenimiento. La API debe validar JWT y rol TECNICO_MANTENIMIENTO.
CREATE FUNCTION cambiar_estado_equipo(p_equipo uuid,p_estado text,p_motivo text,p_usuario uuid)
 RETURNS void LANGUAGE plpgsql SET search_path=almacen,public AS $$
 DECLARE anterior text; BEGIN
 IF p_estado IS NULL OR p_estado NOT IN ('DISPONIBLE','EN_MANTENIMIENTO') OR nullif(btrim(p_motivo),'') IS NULL OR p_usuario IS NULL THEN RAISE EXCEPTION 'Datos invalidos'; END IF;
 SELECT estado_operativo INTO STRICT anterior FROM equipo_hospitalario WHERE id=p_equipo AND estado_custodia<>'BAJA' FOR UPDATE;
 IF anterior=p_estado THEN RAISE EXCEPTION 'Sin cambio de estado'; END IF;
 UPDATE equipo_hospitalario SET estado_operativo=p_estado, bloqueado_revision=false, version=version+1 WHERE id=p_equipo;
 INSERT INTO historial_estado_equipo(equipo_id,estado_anterior,estado_nuevo,motivo,usuario_id) VALUES(p_equipo,anterior,p_estado,p_motivo,p_usuario);
 INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload) VALUES('EQUIPO',p_equipo,'almacen.equipo.estado_actualizado',jsonb_build_object('equipo_id',p_equipo,'estado',p_estado));
 END $$;
REVOKE EXECUTE ON FUNCTION cambiar_estado_equipo(uuid,text,text,uuid) FROM PUBLIC;
CREATE TABLE tipo_atencion (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), area_id uuid NOT NULL REFERENCES area_ref(area_id), clave text NOT NULL, nombre text NOT NULL, UNIQUE(area_id,clave));
CREATE TABLE consumo_previsto (
 tipo_atencion_id uuid REFERENCES tipo_atencion(id), articulo_id uuid REFERENCES articulo(id),
 cantidad_por_atencion numeric(12,4) NOT NULL CHECK(cantidad_por_atencion>0), aprobado_por uuid NOT NULL,
 PRIMARY KEY(tipo_atencion_id,articulo_id));
CREATE TABLE demanda_atencion (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tipo_atencion_id uuid NOT NULL REFERENCES tipo_atencion(id),
 desde date NOT NULL, hasta date NOT NULL CHECK(hasta>=desde), grupo text NOT NULL CHECK(grupo IN ('DERECHOHABIENTE','NO_DERECHOHABIENTE','PENDIENTE')),
 cantidad integer NOT NULL CHECK(cantidad>=0), origen text NOT NULL, UNIQUE(tipo_atencion_id,desde,hasta,grupo));
CREATE VIEW v_capacidad_atencion AS SELECT c.tipo_atencion_id,
 min(floor(coalesce(s.total,0)/c.cantidad_por_atencion)) AS capacidad_teorica
 FROM consumo_previsto c LEFT JOIN (SELECT articulo_id,sum(disponible) total FROM v_existencia_disponible GROUP BY articulo_id) s ON s.articulo_id=c.articulo_id GROUP BY c.tipo_atencion_id;
CREATE TABLE alerta_capacidad (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), demanda_id uuid NOT NULL REFERENCES demanda_atencion(id),
 capacidad integer NOT NULL CHECK(capacidad>=0), deficit integer NOT NULL CHECK(deficit>0), generada_en timestamptz DEFAULT now(), atendida_en timestamptz);
CREATE TABLE transferencia (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), folio text UNIQUE NOT NULL, origen text NOT NULL, destino text NOT NULL,
 estado text NOT NULL CHECK(estado IN ('PREPARADA','DESPACHADA','RECIBIDA','CONCILIADA','CANCELADA')), registrado_por uuid NOT NULL, registrada_en timestamptz DEFAULT now());
CREATE TABLE transferencia_detalle (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), transferencia_id uuid NOT NULL REFERENCES transferencia(id), articulo_id uuid NOT NULL REFERENCES articulo(id), lote_id uuid,
 cantidad_enviada numeric(12,2) NOT NULL CHECK(cantidad_enviada>0), cantidad_recibida numeric(12,2) CHECK(cantidad_recibida>=0), FOREIGN KEY(lote_id,articulo_id) REFERENCES lote(id,articulo_id));
CREATE TABLE registro_contingencia (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), folio text UNIQUE NOT NULL, datos jsonb NOT NULL, registrado_por uuid NOT NULL, ocurrido_en timestamptz NOT NULL, regularizado_en timestamptz, referencia_id uuid);
CREATE TABLE bitacora (
 id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, usuario_id uuid NOT NULL, accion text NOT NULL, entidad text NOT NULL, entidad_id uuid NOT NULL, detalle jsonb, ocurrido_en timestamptz DEFAULT now());
-- Validación de inventario: serializa cambios sobre la existencia para evitar sobre-reservas.
CREATE FUNCTION validar_bloqueo() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,public AS $$
 DECLARE saldo numeric; ocupado numeric; BEGIN
 IF TG_OP='UPDATE' AND NEW.existencia_id<>OLD.existencia_id THEN RAISE EXCEPTION 'No cambiar existencia de un bloqueo'; END IF;
 SELECT cantidad INTO STRICT saldo FROM existencia WHERE id=NEW.existencia_id FOR UPDATE;
 SELECT coalesce(sum(cantidad),0) INTO ocupado FROM reserva_inventario WHERE existencia_id=NEW.existencia_id AND estado='ACTIVA' AND (TG_TABLE_NAME<>'reserva_inventario' OR id<>NEW.id);
 SELECT ocupado+coalesce(sum(cantidad),0) INTO ocupado FROM cuarentena WHERE existencia_id=NEW.existencia_id AND resuelta_en IS NULL AND (TG_TABLE_NAME<>'cuarentena' OR id<>NEW.id);
 IF TG_TABLE_NAME='reserva_inventario' THEN IF NEW.estado='ACTIVA' THEN ocupado:=ocupado+NEW.cantidad; END IF;
 ELSE IF NEW.resuelta_en IS NULL THEN ocupado:=ocupado+NEW.cantidad; END IF; END IF;
 IF ocupado>saldo THEN RAISE EXCEPTION 'Bloqueos superan existencia'; END IF; RETURN NEW; END $$;
CREATE TRIGGER reserva_validar BEFORE INSERT OR UPDATE ON reserva_inventario FOR EACH ROW EXECUTE FUNCTION validar_bloqueo();
CREATE TRIGGER cuarentena_validar BEFORE INSERT OR UPDATE ON cuarentena FOR EACH ROW EXECUTE FUNCTION validar_bloqueo();
CREATE FUNCTION validar_existencia() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,public AS $$
 DECLARE a articulo%ROWTYPE; ocupado numeric; BEGIN
 SELECT * INTO STRICT a FROM articulo WHERE id=NEW.articulo_id;
 IF a.tipo='EQUIPO' OR (a.controla_lote AND NEW.lote_id IS NULL) THEN RAISE EXCEPTION 'Articulo incompatible con existencia'; END IF;
 SELECT coalesce(sum(cantidad),0) INTO ocupado FROM reserva_inventario WHERE existencia_id=NEW.id AND estado='ACTIVA';
 SELECT ocupado+coalesce(sum(cantidad),0) INTO ocupado FROM cuarentena WHERE existencia_id=NEW.id AND resuelta_en IS NULL;
 IF NEW.cantidad<ocupado THEN RAISE EXCEPTION 'Saldo inferior a bloqueos'; END IF; RETURN NEW; END $$;
CREATE TRIGGER existencia_validar BEFORE INSERT OR UPDATE ON existencia FOR EACH ROW EXECUTE FUNCTION validar_existencia();
CREATE FUNCTION validar_equipo() RETURNS trigger LANGUAGE plpgsql SET search_path=almacen,public AS $$ BEGIN
 IF NOT EXISTS(SELECT 1 FROM articulo WHERE id=NEW.articulo_id AND tipo='EQUIPO') THEN RAISE EXCEPTION 'Articulo no es equipo'; END IF;
 RETURN NEW; END $$;
CREATE TRIGGER equipo_validar BEFORE INSERT OR UPDATE ON equipo_hospitalario FOR EACH ROW EXECUTE FUNCTION validar_equipo();
INSERT INTO unidad_medida(clave,nombre) VALUES ('PZA','Pieza'),('CAJA','Caja'),('PAQ','Paquete'),('LT','Litro'),('KG','Kilogramo');
INSERT INTO categoria(clave,nombre) VALUES ('CURACION','Material de curacion'),('MEDICAMENTO','Medicamentos'),('EQUIPO','Equipo hospitalario'),('PAPELERIA','Papeleria'),('LIMPIEZA','Limpieza');
COMMIT;
