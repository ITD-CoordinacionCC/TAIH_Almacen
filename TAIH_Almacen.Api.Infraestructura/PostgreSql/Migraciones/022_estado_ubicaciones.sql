-- Aplicar despues de 021 en la principal. No cambia de base ni modifica saldos.
BEGIN;

CREATE FUNCTION almacen.ubicacion_con_pendientes(p_id uuid) RETURNS boolean
LANGUAGE sql VOLATILE SET search_path=pg_catalog,pg_temp AS $$
 SELECT EXISTS(SELECT FROM almacen.existencia WHERE ubicacion_id=p_id AND cantidad>0)
 OR EXISTS(SELECT FROM almacen.equipo_hospitalario WHERE ubicacion_id=p_id AND estado_custodia IN ('ALMACEN','RESERVADO'))
 OR EXISTS(SELECT FROM almacen.recepcion_detalle d JOIN almacen.recepcion r ON r.id=d.recepcion_id
           WHERE d.ubicacion_destino_id=p_id AND r.estado<>'RECHAZADA' AND NOT EXISTS(SELECT FROM almacen.recepcion_confirmacion rc WHERE rc.recepcion_id=r.id))
 OR EXISTS(SELECT FROM almacen.plan_inventario_fisico p JOIN almacen.conteo_fisico c ON c.id=p.conteo_id
           WHERE p_id=ANY(p.ubicaciones) AND c.estado NOT IN ('CERRADO','CANCELADO'))
 OR EXISTS(SELECT FROM almacen.merma WHERE ubicacion_id=p_id AND disposicion_final IS NULL)
 OR EXISTS(SELECT FROM almacen.transferencia t JOIN almacen.bitacora b ON b.entidad_id=t.id
           AND b.entidad='transferencia' AND b.accion='TRANSFERENCIA_AUTORIZADA'
           WHERE t.estado IN ('PREPARADA','DESPACHADA','RECIBIDA')
             AND (b.detalle->>'OrigenId'=p_id::text OR b.detalle->>'DestinoId'=p_id::text));
$$;

DO $$ BEGIN
 IF EXISTS(SELECT FROM almacen.ubicacion u WHERE NOT u.activo AND almacen.ubicacion_con_pendientes(u.id)) THEN
   RAISE EXCEPTION 'Hay ubicaciones inactivas con saldo o tareas abiertas; conciliar antes de aplicar 022';
 END IF;
END $$;

CREATE FUNCTION almacen.validar_inactivacion_ubicacion() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF OLD.activo AND NOT NEW.activo AND almacen.ubicacion_con_pendientes(OLD.id) THEN
   RAISE EXCEPTION 'La ubicacion tiene existencias, equipos en custodia o tareas abiertas. Resuelvalos antes de inactivarla.';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER ubicacion_validar_inactivacion BEFORE UPDATE OF activo ON almacen.ubicacion
 FOR EACH ROW EXECUTE FUNCTION almacen.validar_inactivacion_ubicacion();

-- Las altas de saldo/tareas toman un bloqueo compartido de la ubicacion.
-- El cambio de estado toma el bloqueo exclusivo de esa fila: ambos se serializan.
CREATE FUNCTION almacen.exigir_ubicaciones_activas(p_ids uuid[]) RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $$
DECLARE v_ubicacion uuid; habilitada boolean;
BEGIN
 FOR v_ubicacion IN SELECT DISTINCT x FROM unnest(p_ids) x WHERE x IS NOT NULL ORDER BY x LOOP
   SELECT u.activo INTO habilitada FROM almacen.ubicacion u WHERE u.id=v_ubicacion FOR SHARE;
   IF habilitada IS DISTINCT FROM true THEN RAISE EXCEPTION 'La ubicacion no esta activa para recibir existencias o tareas nuevas'; END IF;
 END LOOP;
END $$;

CREATE FUNCTION almacen.proteger_trabajo_ubicacion() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE zonas uuid[];
BEGIN
 CASE TG_TABLE_NAME
 WHEN 'existencia' THEN
   IF NEW.cantidad>0 THEN zonas:=ARRAY[NEW.ubicacion_id]; END IF;
 WHEN 'equipo_hospitalario' THEN
   IF NEW.estado_custodia IN ('ALMACEN','RESERVADO') THEN zonas:=ARRAY[NEW.ubicacion_id]; END IF;
 WHEN 'recepcion_detalle' THEN
   IF EXISTS(SELECT FROM almacen.recepcion WHERE id=NEW.recepcion_id AND estado<>'RECHAZADA' AND NOT EXISTS(SELECT FROM almacen.recepcion_confirmacion rc WHERE rc.recepcion_id=NEW.recepcion_id))
     THEN zonas:=ARRAY[NEW.ubicacion_destino_id]; END IF;
 WHEN 'recepcion' THEN
   IF NEW.estado<>'RECHAZADA' AND NOT EXISTS(SELECT FROM almacen.recepcion_confirmacion rc WHERE rc.recepcion_id=NEW.id) THEN
     zonas:=ARRAY(SELECT ubicacion_destino_id FROM almacen.recepcion_detalle WHERE recepcion_id=NEW.id);
   END IF;
 WHEN 'plan_inventario_fisico' THEN
   IF EXISTS(SELECT FROM almacen.conteo_fisico WHERE id=NEW.conteo_id AND estado NOT IN ('CERRADO','CANCELADO'))
     THEN zonas:=NEW.ubicaciones; END IF;
 WHEN 'conteo_fisico' THEN
   IF NEW.estado NOT IN ('CERRADO','CANCELADO') THEN
     SELECT ubicaciones INTO zonas FROM almacen.plan_inventario_fisico WHERE conteo_id=NEW.id;
   END IF;
 WHEN 'merma' THEN
   IF NEW.disposicion_final IS NULL THEN zonas:=ARRAY[NEW.ubicacion_id]; END IF;
 WHEN 'bitacora' THEN
   IF NEW.entidad='transferencia' AND NEW.accion='TRANSFERENCIA_AUTORIZADA'
      AND EXISTS(SELECT FROM almacen.transferencia WHERE id=NEW.entidad_id AND estado IN ('PREPARADA','DESPACHADA','RECIBIDA')) THEN
     zonas:=ARRAY[(NEW.detalle->>'OrigenId')::uuid,(NEW.detalle->>'DestinoId')::uuid];
   END IF;
 WHEN 'transferencia' THEN
   IF NEW.estado IN ('PREPARADA','DESPACHADA','RECIBIDA') THEN
     SELECT ARRAY[(detalle->>'OrigenId')::uuid,(detalle->>'DestinoId')::uuid] INTO zonas
       FROM almacen.bitacora WHERE entidad='transferencia' AND entidad_id=NEW.id AND accion='TRANSFERENCIA_AUTORIZADA'
       ORDER BY id DESC LIMIT 1;
   END IF;
 END CASE;
 PERFORM almacen.exigir_ubicaciones_activas(zonas);
 RETURN NEW;
END $$;

CREATE TRIGGER existencia_ubicacion_activa BEFORE INSERT OR UPDATE ON almacen.existencia
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER equipo_ubicacion_activa BEFORE INSERT OR UPDATE ON almacen.equipo_hospitalario
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER recepcion_detalle_ubicacion_activa BEFORE INSERT OR UPDATE ON almacen.recepcion_detalle
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER recepcion_ubicacion_activa BEFORE UPDATE ON almacen.recepcion
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER plan_ubicacion_activa BEFORE INSERT OR UPDATE ON almacen.plan_inventario_fisico
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER conteo_ubicacion_activa BEFORE UPDATE ON almacen.conteo_fisico
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER merma_ubicacion_activa BEFORE INSERT OR UPDATE ON almacen.merma
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER transferencia_ubicacion_activa BEFORE UPDATE ON almacen.transferencia
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();
CREATE TRIGGER transferencia_autorizacion_ubicacion_activa BEFORE INSERT ON almacen.bitacora
 FOR EACH ROW EXECUTE FUNCTION almacen.proteger_trabajo_ubicacion();

CREATE FUNCTION almacen.cambiar_estado_ubicacion(p_id uuid,p_activo boolean,p_motivo text,p_usuario uuid)
RETURNS TABLE(id uuid,activo boolean,modificado boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE anterior boolean;
BEGIN
 IF p_id IS NULL OR p_activo IS NULL OR p_usuario IS NULL OR p_usuario='00000000-0000-0000-0000-000000000000'::uuid
    OR nullif(btrim(p_motivo),'') IS NULL OR length(p_motivo)>500 THEN
   RAISE EXCEPTION 'Indica ubicacion, estado, motivo y responsable validos';
 END IF;
 SELECT u.activo INTO anterior FROM almacen.ubicacion u WHERE u.id=p_id FOR UPDATE;
 IF NOT FOUND THEN RETURN; END IF;
 IF anterior=p_activo THEN RETURN QUERY SELECT p_id,p_activo,false; RETURN; END IF;
 UPDATE almacen.ubicacion u SET activo=p_activo WHERE u.id=p_id;
 INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
 VALUES(p_usuario,CASE WHEN p_activo THEN 'UBICACION_ACTIVADA' ELSE 'UBICACION_INACTIVADA' END,'ubicacion',p_id,
   jsonb_build_object('activoAnterior',anterior,'activo',p_activo,'motivo',btrim(p_motivo)));
 RETURN QUERY SELECT p_id,p_activo,true;
END $$;
REVOKE ALL ON FUNCTION almacen.ubicacion_con_pendientes(uuid),almacen.validar_inactivacion_ubicacion(),
 almacen.exigir_ubicaciones_activas(uuid[]),almacen.proteger_trabajo_ubicacion(),
 almacen.cambiar_estado_ubicacion(uuid,boolean,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.cambiar_estado_ubicacion(uuid,boolean,text,uuid) TO almacen_escritor;
COMMIT;
