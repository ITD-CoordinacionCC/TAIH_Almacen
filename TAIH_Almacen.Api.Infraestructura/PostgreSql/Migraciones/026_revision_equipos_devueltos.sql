-- Aplicar despues de 025. El cierre de un reporte de Piso no libera prestamos.
BEGIN;
CREATE TABLE almacen.revision_equipo_devuelto (
 operacion_id uuid PRIMARY KEY, equipo_id uuid NOT NULL REFERENCES almacen.equipo_hospitalario(id),
 asignacion_id uuid NOT NULL REFERENCES almacen.asignacion_equipo(id),
 version_origen integer NOT NULL, decision text NOT NULL CHECK(decision IN ('APTO','REQUIERE_MANTENIMIENTO')),
 motivo varchar(1000) NOT NULL, registrado_por uuid NOT NULL, registrado_en timestamptz NOT NULL DEFAULT now(),
 resultado jsonb NOT NULL, UNIQUE(equipo_id,version_origen)
);
GRANT SELECT ON almacen.revision_equipo_devuelto TO almacen_escritor,almacen_lector;
REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON almacen.revision_equipo_devuelto FROM almacen_escritor;
REVOKE ALL ON almacen.revision_equipo_devuelto FROM PUBLIC;
CREATE FUNCTION almacen.revisar_equipo_devuelto(p_operacion uuid,p_equipo uuid,p_version integer,
 p_decision text,p_motivo text,p_actor uuid) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE e almacen.equipo_hospitalario%ROWTYPE; anterior almacen.revision_equipo_devuelto%ROWTYPE;
 asignacion uuid; nuevo text; respuesta jsonb;
BEGIN
 IF p_operacion IS NULL OR p_operacion='00000000-0000-0000-0000-000000000000'::uuid
 OR p_actor IS NULL OR p_actor='00000000-0000-0000-0000-000000000000'::uuid
 OR p_version IS NULL OR p_version<1 OR p_decision IS NULL OR p_decision NOT IN ('APTO','REQUIERE_MANTENIMIENTO')
 OR nullif(btrim(p_motivo),'') IS NULL OR length(p_motivo)>1000 THEN RAISE EXCEPTION 'Dictamen invalido'; END IF;
 PERFORM pg_advisory_xact_lock(hashtextextended('revision-equipo:'||p_operacion::text,0));
 SELECT * INTO anterior FROM almacen.revision_equipo_devuelto WHERE operacion_id=p_operacion;
 IF FOUND THEN
  IF anterior.equipo_id IS DISTINCT FROM p_equipo OR anterior.version_origen IS DISTINCT FROM p_version
   OR anterior.decision IS DISTINCT FROM p_decision OR anterior.motivo IS DISTINCT FROM p_motivo
   OR anterior.registrado_por IS DISTINCT FROM p_actor THEN RAISE EXCEPTION 'Operacion usada con otro dictamen'; END IF;
  RETURN anterior.resultado;
 END IF;
 SELECT * INTO e FROM almacen.equipo_hospitalario WHERE id=p_equipo FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Equipo no encontrado'; END IF;
 IF e.version<>p_version OR e.estado_custodia<>'ALMACEN' OR NOT e.bloqueado_revision
 OR EXISTS(SELECT FROM almacen.asignacion_equipo WHERE equipo_id=p_equipo AND devuelto_en IS NULL)
 OR EXISTS(SELECT FROM almacen.reserva_equipo_domiciliario WHERE equipo_id=p_equipo) THEN
  RAISE EXCEPTION 'El equipo cambio o no esta pendiente de revision en almacen';
 END IF;
 SELECT id INTO asignacion FROM almacen.asignacion_equipo
 WHERE equipo_id=p_equipo AND devuelto_en IS NOT NULL ORDER BY devuelto_en DESC,id DESC LIMIT 1;
 IF asignacion IS NULL THEN RAISE EXCEPTION 'El equipo no tiene devolucion registrada'; END IF;
 IF p_decision='APTO' THEN
  PERFORM a.id FROM almacen.articulo a WHERE a.id=e.articulo_id AND a.activo FOR SHARE;
  IF NOT FOUND THEN RAISE EXCEPTION 'Articulo inactivo'; END IF;
  PERFORM u.id FROM almacen.ubicacion u WHERE u.id=e.ubicacion_id AND u.activo AND u.almacen='CENTRAL' FOR SHARE;
  IF NOT FOUND THEN RAISE EXCEPTION 'Ubicacion de retorno no habilitada'; END IF;
 END IF;
 nuevo:=CASE WHEN p_decision='APTO' THEN 'DISPONIBLE' ELSE 'EN_MANTENIMIENTO' END;
 UPDATE almacen.equipo_hospitalario SET estado_operativo=nuevo,bloqueado_revision=p_decision<>'APTO',version=version+1 WHERE id=p_equipo;
 respuesta:=jsonb_build_object('operacionId',p_operacion,'equipoId',p_equipo,'numeroInventario',e.numero_inventario,
  'decision',p_decision,'estadoOperativo',nuevo,'bloqueadoRevision',p_decision<>'APTO','version',e.version+1);
 INSERT INTO almacen.revision_equipo_devuelto(operacion_id,equipo_id,asignacion_id,version_origen,decision,motivo,registrado_por,resultado)
 VALUES(p_operacion,p_equipo,asignacion,p_version,p_decision,p_motivo,p_actor,respuesta);
 INSERT INTO almacen.historial_estado_equipo(equipo_id,estado_anterior,estado_nuevo,motivo,usuario_id)
 VALUES(p_equipo,e.estado_operativo,nuevo,p_motivo,p_actor);
 INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
 VALUES(p_actor,'REVISION_EQUIPO_DEVUELTO','equipo_hospitalario',p_equipo,
  jsonb_build_object('operacionId',p_operacion,'asignacionId',asignacion,'decision',p_decision,'versionOrigen',p_version));
 INSERT INTO almacen.outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
 VALUES('EQUIPO',p_equipo,'almacen.equipo.estado_actualizado',respuesta);
 RETURN respuesta;
END $$;
REVOKE ALL ON FUNCTION almacen.revisar_equipo_devuelto(uuid,uuid,integer,text,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.revisar_equipo_devuelto(uuid,uuid,integer,text,text,uuid) TO almacen_escritor;
COMMIT;
