-- Prestamos domiciliarios: aplicar despues de 024_reportes_mantenimiento_piso.
-- Antes se llamaba 024_prestamos_equipo.sql. Si ya se aplico esa version,
-- estas estructuras ya existen: no volver a ejecutarla. Ver guia de integracion TS.
BEGIN;
CREATE TABLE almacen.solicitud_equipo (
 id uuid PRIMARY KEY, folio text NOT NULL UNIQUE,
 area_id uuid NOT NULL REFERENCES almacen.area_ref(area_id),
 folio_referencia varchar(100) NOT NULL, paciente_uuid uuid NOT NULL,
 solicitado_por uuid NOT NULL, fecha_requerida timestamptz NOT NULL,
 datos_originales jsonb NOT NULL,
 estado text NOT NULL DEFAULT 'SOLICITADO' CHECK(estado IN ('SOLICITADO','AUTORIZADO','RECHAZADO','CANCELADO')),
 motivo varchar(500), creada_en timestamptz NOT NULL DEFAULT now(),
 UNIQUE(area_id,folio_referencia)
);
CREATE TABLE almacen.solicitud_equipo_partida (
 solicitud_id uuid NOT NULL REFERENCES almacen.solicitud_equipo(id),
 articulo_id uuid NOT NULL REFERENCES almacen.articulo(id),
 solicitada integer NOT NULL CHECK(solicitada BETWEEN 1 AND 100),
 autorizada integer NOT NULL DEFAULT 0 CHECK(autorizada>=0 AND autorizada<=solicitada),
 PRIMARY KEY(solicitud_id,articulo_id)
);
-- El paciente no es un area: la custodia se atribuye al area gestora y se
-- enlaza explicitamente con el prestamo y el receptor domiciliario.
ALTER TABLE almacen.asignacion_equipo
 ADD COLUMN solicitud_equipo_id uuid REFERENCES almacen.solicitud_equipo(id),
 ADD COLUMN receptor_domiciliario jsonb,
 ADD COLUMN fecha_prevista_devolucion timestamptz;
ALTER TABLE almacen.asignacion_equipo ADD CONSTRAINT ck_asignacion_domiciliaria
 CHECK(solicitud_equipo_id IS NULL OR (receptor_domiciliario IS NOT NULL AND fecha_prevista_devolucion IS NOT NULL));
CREATE INDEX ix_asignacion_solicitud_equipo ON almacen.asignacion_equipo(solicitud_equipo_id);
CREATE TABLE almacen.reserva_equipo_domiciliario (
 equipo_id uuid PRIMARY KEY REFERENCES almacen.equipo_hospitalario(id),
 solicitud_id uuid NOT NULL REFERENCES almacen.solicitud_equipo(id)
);
CREATE INDEX ix_reserva_equipo_solicitud ON almacen.reserva_equipo_domiciliario(solicitud_id);
CREATE TABLE almacen.operacion_prestamo_equipo (
 operacion_id uuid PRIMARY KEY, solicitud_id uuid NOT NULL REFERENCES almacen.solicitud_equipo(id),
 tipo text NOT NULL, datos jsonb NOT NULL, resultado jsonb NOT NULL,
 registrada_en timestamptz NOT NULL DEFAULT now()
);
CREATE FUNCTION almacen.auditar_prestamo_equipo(p_actor uuid,p_id uuid,p_accion text)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF p_actor IS NULL OR p_actor='00000000-0000-0000-0000-000000000000'::uuid
    OR p_accion NOT IN ('SOLICITADO','AUTORIZADO','RECHAZADO','CANCELADO','ENTREGA','DEVOLUCION')
    OR NOT EXISTS(SELECT FROM almacen.solicitud_equipo WHERE id=p_id) THEN
   RAISE EXCEPTION 'Evento de prestamo no permitido';
 END IF;
 INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id)
 VALUES(p_actor,'PRESTAMO_EQUIPO_'||p_accion,'solicitud_equipo',p_id);
END $$;
REVOKE ALL ON FUNCTION almacen.auditar_prestamo_equipo(uuid,uuid,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.auditar_prestamo_equipo(uuid,uuid,text) TO almacen_escritor;
GRANT SELECT,INSERT,UPDATE ON almacen.solicitud_equipo,almacen.solicitud_equipo_partida TO almacen_escritor;
GRANT SELECT,INSERT ON almacen.operacion_prestamo_equipo TO almacen_escritor;
GRANT SELECT,INSERT,DELETE ON almacen.reserva_equipo_domiciliario TO almacen_escritor;
GRANT SELECT ON almacen.solicitud_equipo,almacen.solicitud_equipo_partida,almacen.operacion_prestamo_equipo TO almacen_lector;
COMMIT;
