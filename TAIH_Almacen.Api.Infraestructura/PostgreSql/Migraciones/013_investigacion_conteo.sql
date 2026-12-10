BEGIN;
CREATE TABLE almacen.investigacion_conteo (
    id uuid PRIMARY KEY,
    captura_id uuid NOT NULL REFERENCES almacen.captura_inventario_fisico(id),
    contador_id uuid NOT NULL,
    solicitado_por uuid NOT NULL,
    solicitado_en timestamptz NOT NULL DEFAULT now(),
    motivo text NOT NULL CHECK(btrim(motivo)<>''),
    estado text NOT NULL DEFAULT 'ORDENADA' CHECK(estado IN ('ORDENADA','RECONTADA','CONCILIADA','ESCALADA')),
    solicitud jsonb NOT NULL,
    resolucion jsonb,
    resuelto_por uuid,
    resuelto_en timestamptz
);
CREATE TABLE almacen.reconteo_fisico (
    investigacion_id uuid PRIMARY KEY REFERENCES almacen.investigacion_conteo(id),
    cantidad numeric(12,2) NOT NULL CHECK(cantidad>=0),
    cantidad_conciliada numeric,
    diferencia numeric GENERATED ALWAYS AS (cantidad-cantidad_conciliada) STORED,
    saldo_operativo numeric,
    movimiento_corte bigint NOT NULL,
    movimientos jsonb NOT NULL,
    evidencia text NOT NULL CHECK(btrim(evidencia)<>''),
    observacion text,
    responsable uuid NOT NULL,
    registrado_en timestamptz NOT NULL,
    solicitud jsonb NOT NULL
);
GRANT SELECT ON almacen.investigacion_conteo,almacen.reconteo_fisico TO almacen_lector,almacen_escritor;

CREATE FUNCTION almacen.gestionar_investigacion(p_id uuid,p_accion text,p_datos jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE i investigacion_conteo%ROWTYPE; o captura_inventario_fisico%ROWTYPE;
    c conteo_fisico%ROWTYPE; p plan_inventario_fisico%ROWTYPE; r reconteo_fisico%ROWTYPE;
    solicitud_actual jsonb; contador uuid; unidades numeric; suma numeric; marca bigint;
    movimientos_actuales jsonb; conciliado numeric; saldo_actual numeric; instante timestamptz;
    requiere_escalamiento boolean;
BEGIN
    IF p_id IS NULL OR p_actor IS NULL OR p_accion IS NULL OR p_accion NOT IN ('ORDENAR','RECONTAR','RESOLVER') THEN
        RAISE EXCEPTION 'Operacion de investigacion incompleta';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_id::text,0));
    SELECT * INTO i FROM investigacion_conteo WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN
        IF p_accion<>'ORDENAR' THEN RAISE EXCEPTION 'Investigacion inexistente'; END IF;
        SELECT * INTO o FROM captura_inventario_fisico WHERE id=(p_datos->>'capturaId')::uuid;
    ELSE
        SELECT * INTO o FROM captura_inventario_fisico WHERE id=i.captura_id;
    END IF;
    IF NOT FOUND THEN RAISE EXCEPTION 'Captura original inexistente'; END IF;
    SELECT * INTO STRICT c FROM conteo_fisico WHERE id=o.conteo_id FOR UPDATE;
    SELECT * INTO STRICT p FROM plan_inventario_fisico WHERE conteo_id=c.id;
    IF p_accion IN ('ORDENAR','RESOLVER') AND p_actor<>c.responsable_id THEN
        RAISE EXCEPTION 'Solo el responsable del inventario puede ordenar y resolver la investigacion';
    END IF;
    IF p_accion='RECONTAR' AND (p_actor<>i.contador_id OR p_actor=o.responsable) THEN
        RAISE EXCEPTION 'El reconteo requiere el segundo contador asignado';
    END IF;
    solicitud_actual:=jsonb_build_object('datos',p_datos,'actor',p_actor);
    IF p_accion='ORDENAR' AND i.id IS NOT NULL THEN
        IF i.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'Identificador reutilizado con otra orden'; END IF;
        RETURN p_id;
    END IF;
    IF p_accion='RECONTAR' THEN
        SELECT * INTO r FROM reconteo_fisico WHERE investigacion_id=p_id;
        IF FOUND THEN
            IF r.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'El reconteo original no puede sustituirse'; END IF;
            RETURN p_id;
        END IF;
    END IF;
    IF p_accion='RESOLVER' AND i.resolucion IS NOT NULL THEN
        IF i.resolucion<>solicitud_actual THEN RAISE EXCEPTION 'La resolucion ya fue registrada'; END IF;
        RETURN p_id;
    END IF;
    IF c.estado NOT IN ('EN_CONTEO','EN_REVISION') THEN RAISE EXCEPTION 'Inventario cerrado o no abierto'; END IF;
    IF p_accion='ORDENAR' THEN
        contador:=(p_datos->>'contadorId')::uuid;
        IF contador IS NULL OR contador=o.responsable OR contador='00000000-0000-0000-0000-000000000000'::uuid
            OR nullif(btrim(p_datos->>'motivo'),'') IS NULL THEN
            RAISE EXCEPTION 'Indique motivo y segundo contador distinto del original';
        END IF;
        IF o.diferencia=0 AND NOT o.inesperado AND o.incidencia IS NULL THEN
            RAISE EXCEPTION 'La captura no tiene diferencia ni incidencia que investigar';
        END IF;
        INSERT INTO investigacion_conteo(id,captura_id,contador_id,solicitado_por,motivo,solicitud)
           VALUES(p_id,o.id,contador,p_actor,p_datos->>'motivo',solicitud_actual);
    ELSIF p_accion='RECONTAR' THEN
        unidades:=(p_datos->>'cantidad')::numeric;
        IF i.estado<>'ORDENADA' OR unidades IS NULL OR unidades<0 OR unidades<>round(unidades,2)
          OR unidades>9999999999.99 OR (o.tipo='EQUIPO' AND unidades NOT IN (0,1))
          OR (o.tipo='ZONA_VACIA' AND unidades<>0) OR nullif(btrim(p_datos->>'evidencia'),'') IS NULL THEN
            RAISE EXCEPTION 'Reconteo o evidencia incompletos';
        END IF;
        LOCK TABLE existencia,movimiento,equipo_hospitalario IN SHARE MODE;
        instante:=clock_timestamp();
        SELECT coalesce(max(id),0) INTO marca FROM movimiento;
        SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m.id),'[]'),
            coalesce(sum(CASE WHEN m.tipo IN ('ENTRADA','DEVOLUCION_AREA','AJUSTE_POSITIVO','TRASPASO_ENTRADA')
                             THEN m.cantidad ELSE -m.cantidad END),0)
          INTO movimientos_actuales,suma FROM movimiento m
          WHERE o.tipo='MATERIAL' AND m.id>p.movimiento_corte AND m.id<=marca
            AND m.articulo_id=o.articulo_id AND m.lote_id IS NOT DISTINCT FROM o.lote_id AND m.ubicacion_id=o.ubicacion_id;
        -- Equipos y referencias pendientes requieren investigacion especifica de custodia/origen.
        conciliado:=CASE WHEN o.tipo='MATERIAL' THEN o.cantidad_corte+suma ELSE NULL END;
        SELECT cantidad INTO saldo_actual FROM existencia WHERE articulo_id=o.articulo_id
            AND lote_id IS NOT DISTINCT FROM o.lote_id AND ubicacion_id=o.ubicacion_id AND o.tipo='MATERIAL';
        INSERT INTO reconteo_fisico(investigacion_id,cantidad,cantidad_conciliada,saldo_operativo,movimiento_corte,movimientos,
            evidencia,observacion,responsable,registrado_en,solicitud)
          VALUES(p_id,unidades,conciliado,saldo_actual,marca,movimientos_actuales,p_datos->>'evidencia',
             p_datos->>'observacion',p_actor,instante,solicitud_actual);
        UPDATE investigacion_conteo SET estado='RECONTADA' WHERE id=p_id;
    ELSE
        SELECT * INTO r FROM reconteo_fisico WHERE investigacion_id=p_id;
        IF NOT FOUND THEN RAISE EXCEPTION 'Registre el reconteo antes de resolver'; END IF;
        requiere_escalamiento:=r.diferencia IS NULL OR r.diferencia<>0 OR o.incidencia IS NOT NULL
            OR r.cantidad_conciliada IS DISTINCT FROM r.saldo_operativo;
        IF nullif(btrim(p_datos->>'causa'),'') IS NULL OR nullif(btrim(p_datos->>'propuesta'),'') IS NULL
            OR nullif(btrim(p_datos->>'evidencia'),'') IS NULL
            OR (requiere_escalamiento AND nullif(btrim(p_datos->>'autoridad'),'') IS NULL) THEN
            RAISE EXCEPTION 'Indique causa, propuesta, evidencia y autoridad cuando persiste la diferencia u origen pendiente';
        END IF;
        UPDATE investigacion_conteo SET estado=CASE WHEN requiere_escalamiento THEN 'ESCALADA' ELSE 'CONCILIADA' END,
            resolucion=solicitud_actual,resuelto_por=p_actor,resuelto_en=clock_timestamp() WHERE id=p_id;
        IF requiere_escalamiento THEN
            INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,payload)
              VALUES('INVESTIGACION_CONTEO',p_id,'almacen.inventario.diferencia_escalada',
                 jsonb_build_object('conteoId',c.id,'capturaId',o.id,'autoridad',p_datos->>'autoridad',
                    'causa',p_datos->>'causa','propuesta',p_datos->>'propuesta'));
        END IF;
    END IF;
    RETURN p_id;
END $$;
REVOKE ALL ON FUNCTION almacen.gestionar_investigacion(uuid,text,jsonb,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.gestionar_investigacion(uuid,text,jsonb,uuid) TO almacen_escritor;
COMMIT;
