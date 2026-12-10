BEGIN;
-- Una fila por zona; el administrador configura el perfil antes de inspeccionar.
CREATE TABLE almacen.programa_resguardo (
    ubicacion_id uuid PRIMARY KEY REFERENCES almacen.ubicacion(id),
    intervalo_minutos integer NOT NULL CHECK(intervalo_minutos BETWEEN 1 AND 525600),
    temperatura_min numeric(6,2), temperatura_max numeric(6,2),
    humedad_min numeric(5,2), humedad_max numeric(5,2),
    verificar_limpieza boolean NOT NULL, verificar_seguridad boolean NOT NULL,
    destinatario text NOT NULL CHECK(btrim(destinatario)<>''),
    CHECK ((temperatura_min IS NULL)=(temperatura_max IS NULL) AND temperatura_min<=temperatura_max),
    CHECK ((humedad_min IS NULL)=(humedad_max IS NULL) AND humedad_min>=0 AND humedad_max<=100 AND humedad_min<=humedad_max),
    CHECK (temperatura_min IS NOT NULL OR humedad_min IS NOT NULL OR verificar_limpieza OR verificar_seguridad)
);
ALTER TABLE almacen.condicion_resguardo ADD COLUMN limpieza_conforme boolean,
    ADD COLUMN seguridad_conforme boolean, ADD COLUMN equipo_disponible boolean, ADD COLUMN evidencia text;
CREATE TABLE almacen.incidencia_resguardo (
    inspeccion_id uuid PRIMARY KEY REFERENCES almacen.condicion_resguardo(id),
    desde timestamptz NOT NULL, hasta timestamptz NOT NULL,
    destinatario text NOT NULL, motivos text[] NOT NULL,
    productos jsonb NOT NULL, perfil jsonb NOT NULL
);
GRANT SELECT ON almacen.programa_resguardo TO almacen_escritor;
GRANT SELECT,INSERT ON almacen.incidencia_resguardo TO almacen_escritor;
GRANT SELECT ON almacen.programa_resguardo, almacen.incidencia_resguardo TO almacen_lector;

CREATE OR REPLACE FUNCTION almacen.inspeccionar_resguardo(zona uuid, actor uuid, temp numeric, hum numeric,
    limpia boolean, segura boolean, equipo boolean, nota text, prueba text)
RETURNS uuid LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE p programa_resguardo%ROWTYPE; registro uuid; instante timestamptz:=statement_timestamp();
        causas text[]:='{}';
BEGIN
    SELECT pr.* INTO p FROM programa_resguardo pr JOIN ubicacion u ON u.id=pr.ubicacion_id
      WHERE u.id=zona AND u.almacen='CENTRAL' AND u.activo FOR SHARE OF u;
    IF NOT FOUND THEN RAISE EXCEPTION 'Zona CENTRAL sin programa activo'; END IF;
    IF NOT equipo AND (p.temperatura_min IS NOT NULL OR p.humedad_min IS NOT NULL) THEN
        causas:=array_append(causas,'EQUIPO_NO_DISPONIBLE');
    END IF;
    IF p.temperatura_min IS NOT NULL THEN
        IF temp IS NULL THEN causas:=array_append(causas,'TEMPERATURA_AUSENTE');
        ELSIF temp NOT BETWEEN p.temperatura_min AND p.temperatura_max THEN causas:=array_append(causas,'TEMPERATURA_FUERA_DE_RANGO'); END IF;
    END IF;
    IF p.humedad_min IS NOT NULL THEN
        IF hum IS NULL THEN causas:=array_append(causas,'HUMEDAD_AUSENTE');
        ELSIF hum NOT BETWEEN p.humedad_min AND p.humedad_max THEN causas:=array_append(causas,'HUMEDAD_FUERA_DE_RANGO'); END IF;
    END IF;
    IF p.verificar_limpieza AND limpia IS DISTINCT FROM true THEN causas:=array_append(causas,'LIMPIEZA_PENDIENTE_O_NO_CONFORME'); END IF;
    IF p.verificar_seguridad AND segura IS DISTINCT FROM true THEN causas:=array_append(causas,'SEGURIDAD_PENDIENTE_O_NO_CONFORME'); END IF;
    INSERT INTO condicion_resguardo(ubicacion_id,usuario_id,temperatura,humedad,registrado_en,limpieza_conforme,
        seguridad_conforme,equipo_disponible,observacion,evidencia)
      VALUES(zona,actor,temp,hum,instante,limpia,segura,equipo,nota,prueba) RETURNING id INTO registro;
    IF cardinality(causas)>0 THEN
        INSERT INTO incidencia_resguardo
        SELECT registro,instante-make_interval(mins=>p.intervalo_minutos),instante,p.destinatario,causas,
          coalesce(jsonb_agg(jsonb_build_object('articuloId',articulo_id,'loteId',lote_id,'cantidad',cantidad)
                     ORDER BY articulo_id,lote_id),'[]'),to_jsonb(p)
          FROM existencia WHERE ubicacion_id=zona AND cantidad>0;
    END IF;
    RETURN registro;
END $$;
REVOKE ALL ON FUNCTION almacen.inspeccionar_resguardo(uuid,uuid,numeric,numeric,boolean,boolean,boolean,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.inspeccionar_resguardo(uuid,uuid,numeric,numeric,boolean,boolean,boolean,text,text) TO almacen_escritor;
COMMIT;
