-- CU-02: capacidad expresada en UNA unidad base; NULL significa sin limite configurado.
BEGIN;
ALTER TABLE almacen.ubicacion
 ADD COLUMN zona_clave varchar(30) NOT NULL DEFAULT 'SIN-ASIGNAR' CHECK(length(btrim(zona_clave))>0),
 ADD COLUMN capacidad_maxima numeric(12,2),
 ADD COLUMN unidad_capacidad varchar(10) REFERENCES almacen.unidad_medida(clave),
 ADD CONSTRAINT ck_capacidad_ubicacion CHECK(
   (capacidad_maxima IS NULL AND unidad_capacidad IS NULL) OR
   (capacidad_maxima IS NOT NULL AND capacidad_maxima>0 AND unidad_capacidad IS NOT NULL));

CREATE FUNCTION almacen.ocupacion_ubicacion(p_id uuid) RETURNS numeric
LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $$
 SELECT coalesce((SELECT sum(cantidad) FROM almacen.existencia WHERE ubicacion_id=p_id),0)
      +(SELECT count(*) FROM almacen.equipo_hospitalario WHERE ubicacion_id=p_id AND estado_custodia IN ('ALMACEN','RESERVADO'));
$$;

CREATE FUNCTION almacen.validar_configuracion_ubicacion() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF NEW.capacidad_maxima IS NOT NULL AND almacen.ocupacion_ubicacion(NEW.id)>NEW.capacidad_maxima THEN
   RAISE EXCEPTION 'La capacidad propuesta es menor que la ocupacion actual';
 END IF;
 IF EXISTS(SELECT FROM almacen.existencia e JOIN almacen.articulo a ON a.id=e.articulo_id
     WHERE e.ubicacion_id=NEW.id AND e.cantidad>0 AND (a.condicion_almacenamiento<>NEW.condicion
       OR (NEW.unidad_capacidad IS NOT NULL AND a.unidad_medida<>NEW.unidad_capacidad)))
 OR EXISTS(SELECT FROM almacen.equipo_hospitalario e JOIN almacen.articulo a ON a.id=e.articulo_id
     WHERE e.ubicacion_id=NEW.id AND e.estado_custodia IN ('ALMACEN','RESERVADO')
       AND (a.condicion_almacenamiento<>NEW.condicion OR (NEW.unidad_capacidad IS NOT NULL AND a.unidad_medida<>NEW.unidad_capacidad))) THEN
   RAISE EXCEPTION 'El perfil o la unidad de capacidad son incompatibles con las existencias actuales';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER ubicacion_validar_configuracion BEFORE UPDATE OF capacidad_maxima,unidad_capacidad,condicion ON almacen.ubicacion
 FOR EACH ROW EXECUTE FUNCTION almacen.validar_configuracion_ubicacion();

CREATE FUNCTION almacen.validar_ingreso_ubicacion() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE u almacen.ubicacion; a almacen.articulo; previo numeric:=0; ingreso numeric; ocupado numeric;
BEGIN
 IF TG_TABLE_NAME='existencia' THEN
   IF NEW.cantidad=0 THEN RETURN NEW; END IF;
   ingreso:=NEW.cantidad;
   IF TG_OP='UPDATE' AND OLD.ubicacion_id=NEW.ubicacion_id THEN previo:=OLD.cantidad; END IF;
 ELSE
   IF NEW.ubicacion_id IS NULL OR NEW.estado_custodia NOT IN ('ALMACEN','RESERVADO') THEN RETURN NEW; END IF;
   ingreso:=1;
   IF TG_OP='UPDATE' AND OLD.ubicacion_id=NEW.ubicacion_id AND OLD.estado_custodia IN ('ALMACEN','RESERVADO') THEN previo:=1; END IF;
 END IF;
 -- FOR UPDATE serializa dos ingresos que compiten por la ultima capacidad.
 SELECT * INTO u FROM almacen.ubicacion WHERE id=NEW.ubicacion_id FOR UPDATE;
 SELECT * INTO a FROM almacen.articulo WHERE id=NEW.articulo_id;
 IF NOT u.activo OR a.condicion_almacenamiento<>u.condicion
    OR (u.unidad_capacidad IS NOT NULL AND a.unidad_medida<>u.unidad_capacidad) THEN
   RAISE EXCEPTION 'Ubicacion inactiva o incompatible con el perfil o unidad del articulo';
 END IF;
 ocupado:=almacen.ocupacion_ubicacion(u.id)-previo+ingreso;
 IF u.capacidad_maxima IS NOT NULL AND ocupado>u.capacidad_maxima THEN
   RAISE EXCEPTION 'La ubicacion no tiene capacidad suficiente; consulte ubicaciones alternativas';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER a_ingreso_capacidad BEFORE INSERT OR UPDATE ON almacen.existencia
 FOR EACH ROW EXECUTE FUNCTION almacen.validar_ingreso_ubicacion();
CREATE TRIGGER a_equipo_capacidad BEFORE INSERT OR UPDATE ON almacen.equipo_hospitalario
 FOR EACH ROW EXECUTE FUNCTION almacen.validar_ingreso_ubicacion();

CREATE FUNCTION almacen.configurar_ubicacion(p_id uuid,p_zona text,p_condicion text,p_capacidad numeric,p_unidad text,p_motivo text,p_usuario uuid)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF p_usuario IS NULL OR p_usuario='00000000-0000-0000-0000-000000000000'::uuid
    OR nullif(btrim(p_motivo),'') IS NULL OR length(p_motivo)>500
    OR nullif(btrim(p_zona),'') IS NULL OR length(p_zona)>30
    OR p_condicion IS NULL OR p_condicion NOT IN ('AMBIENTE','REFRIGERADO','CONTROLADO','INFLAMABLE')
    OR (p_capacidad IS NULL)<>(p_unidad IS NULL)
    OR (p_capacidad IS NOT NULL AND (p_capacidad<=0 OR p_capacidad>9999999999.99 OR round(p_capacidad,2)<>p_capacidad))
    OR (p_unidad IS NOT NULL AND NOT EXISTS(SELECT FROM almacen.unidad_medida WHERE clave=p_unidad)) THEN
   RAISE EXCEPTION 'Configuracion de zona, perfil, capacidad, unidad o responsable invalida';
 END IF;
 PERFORM 1 FROM almacen.ubicacion WHERE id=p_id FOR UPDATE;
 IF NOT FOUND THEN RETURN false; END IF;
 IF EXISTS(SELECT FROM almacen.ubicacion WHERE id=p_id AND (zona_clave,condicion,capacidad_maxima,unidad_capacidad)
   IS NOT DISTINCT FROM (btrim(p_zona),p_condicion,p_capacidad,p_unidad)) THEN RETURN true; END IF;
 UPDATE almacen.ubicacion SET zona_clave=btrim(p_zona),condicion=p_condicion,capacidad_maxima=p_capacidad,unidad_capacidad=p_unidad WHERE id=p_id;
 INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
 VALUES(p_usuario,'UBICACION_CONFIGURADA','ubicacion',p_id,
   jsonb_build_object('zona',btrim(p_zona),'condicion',p_condicion,'capacidadMaxima',p_capacidad,'unidadCapacidad',p_unidad,'motivo',btrim(p_motivo)));
 RETURN true;
END $$;
REVOKE ALL ON FUNCTION almacen.validar_configuracion_ubicacion(),almacen.validar_ingreso_ubicacion(),
 almacen.configurar_ubicacion(uuid,text,text,numeric,text,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.configurar_ubicacion(uuid,text,text,numeric,text,text,uuid) TO almacen_escritor;
COMMIT;
