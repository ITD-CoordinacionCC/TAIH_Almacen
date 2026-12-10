BEGIN;
CREATE TABLE almacen.cierre_inventario_fisico (
    operacion_id uuid PRIMARY KEY,
    conteo_id uuid NOT NULL UNIQUE REFERENCES almacen.conteo_fisico(id),
    autorizado_por uuid NOT NULL,
    autorizado_en timestamptz NOT NULL DEFAULT now(),
    evidencia text NOT NULL,
    destinatario text NOT NULL,
    solicitud jsonb NOT NULL,
    acta jsonb
);
ALTER TABLE almacen.investigacion_conteo ADD COLUMN cierre_operacion_id uuid
    REFERENCES almacen.cierre_inventario_fisico(operacion_id);
CREATE TABLE almacen.partida_cierre_inventario (
    operacion_id uuid NOT NULL REFERENCES almacen.cierre_inventario_fisico(operacion_id),
    numero integer NOT NULL,
    captura_id uuid NOT NULL REFERENCES almacen.captura_inventario_fisico(id),
    detalle_id uuid REFERENCES almacen.conteo_detalle(id),
    equipo_id uuid REFERENCES almacen.equipo_hospitalario(id),
    investigacion_id uuid REFERENCES almacen.investigacion_conteo(id),
    saldo_previo numeric NOT NULL,
    cantidad_aprobada numeric NOT NULL,
    diferencia numeric GENERATED ALWAYS AS (cantidad_aprobada-saldo_previo) STORED,
    justificacion text NOT NULL,
    evidencia text NOT NULL,
    movimiento_id bigint UNIQUE REFERENCES almacen.movimiento(id),
    PRIMARY KEY(operacion_id,numero),
    UNIQUE(operacion_id,detalle_id),
    UNIQUE(operacion_id,equipo_id)
);
CREATE UNIQUE INDEX cierre_captura_simple_unica ON almacen.partida_cierre_inventario(operacion_id,captura_id)
   WHERE detalle_id IS NULL AND equipo_id IS NULL;
GRANT SELECT ON almacen.cierre_inventario_fisico,almacen.partida_cierre_inventario TO almacen_lector,almacen_escritor;

CREATE FUNCTION almacen.cerrar_inventario(p_conteo uuid,p_operacion uuid,p_actor uuid,p_evidencia text,p_destinatario text,p_partidas jsonb)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=almacen,pg_temp AS $$
DECLARE anterior cierre_inventario_fisico%ROWTYPE; c conteo_fisico%ROWTYPE; p plan_inventario_fisico%ROWTYPE;
    o captura_inventario_fisico%ROWTYPE; d conteo_detalle%ROWTYPE; i investigacion_conteo%ROWTYPE;
    r reconteo_fisico%ROWTYPE; e existencia%ROWTYPE; equipo equipo_hospitalario%ROWTYPE;
    fila jsonb; solicitud_actual jsonb; lineas jsonb; num integer:=0; esperado numeric; aprobado numeric;
    corte numeric; medido numeric; actual numeric; conciliado numeric; suma numeric; delta numeric;
    articulo_uuid uuid; lote_uuid uuid; equipo_uuid uuid; detalle_uuid uuid; marca bigint;
    movimiento_nuevo bigint; necesita_investigacion boolean;
BEGIN
    IF p_operacion IS NULL OR p_actor IS NULL OR nullif(btrim(p_evidencia),'') IS NULL
      OR nullif(btrim(p_destinatario),'') IS NULL OR jsonb_typeof(p_partidas) IS DISTINCT FROM 'array' THEN
        RAISE EXCEPTION 'Autorizacion de cierre incompleta';
    END IF;
    SELECT coalesce(jsonb_agg(x ORDER BY x->>'capturaId',x->>'detalleId',x->>'equipoId'),'[]') INTO lineas FROM jsonb_array_elements(p_partidas) x;
    solicitud_actual:=jsonb_build_object('conteo',p_conteo,'actor',p_actor,'evidencia',p_evidencia,'destinatario',p_destinatario,'partidas',lineas);
    PERFORM pg_advisory_xact_lock(hashtextextended(p_operacion::text,0));
    SELECT * INTO anterior FROM cierre_inventario_fisico WHERE operacion_id=p_operacion;
    IF FOUND THEN
        IF anterior.solicitud<>solicitud_actual THEN RAISE EXCEPTION 'Operacion de cierre reutilizada con datos distintos'; END IF;
        RETURN p_operacion;
    END IF;
    SELECT * INTO c FROM conteo_fisico WHERE id=p_conteo FOR UPDATE;
    IF NOT FOUND OR c.estado NOT IN ('EN_CONTEO','EN_REVISION') THEN RAISE EXCEPTION 'Inventario no abierto o ya cerrado'; END IF;
    SELECT * INTO p FROM plan_inventario_fisico WHERE conteo_id=p_conteo;
    IF NOT FOUND OR p.corte_en IS NULL THEN RAISE EXCEPTION 'Falta corte documentado'; END IF;
    IF EXISTS(SELECT FROM captura_inventario_fisico cap WHERE cap.conteo_id=p_conteo AND cap.estado='PENDIENTE'
          AND NOT EXISTS(SELECT FROM captura_inventario_fisico res WHERE res.resuelve_id=cap.id))
       OR EXISTS(SELECT FROM conteo_detalle WHERE conteo_id=p_conteo AND cantidad_contada IS NULL)
       OR EXISTS(SELECT FROM unnest(p.ubicaciones) z WHERE NOT EXISTS(
          SELECT FROM captura_inventario_fisico cap WHERE cap.conteo_id=p_conteo AND cap.ubicacion_id=z AND cap.estado='CAPTURADO'))
       OR EXISTS(SELECT FROM investigacion_conteo inv JOIN captura_inventario_fisico ori ON ori.id=inv.captura_id
          WHERE ori.conteo_id=p_conteo AND inv.resolucion IS NULL) THEN
        RAISE EXCEPTION 'Faltan capturas, identificacion o investigaciones resueltas';
    END IF;
    LOCK TABLE existencia,movimiento,equipo_hospitalario IN SHARE ROW EXCLUSIVE MODE;
    INSERT INTO cierre_inventario_fisico(operacion_id,conteo_id,autorizado_por,evidencia,destinatario,solicitud)
       VALUES(p_operacion,p_conteo,p_actor,p_evidencia,p_destinatario,solicitud_actual);
    FOR fila IN SELECT value FROM jsonb_array_elements(lineas) LOOP
        num:=num+1;
        detalle_uuid:=(fila->>'detalleId')::uuid;
        equipo_uuid:=(fila->>'equipoId')::uuid;
        esperado:=(fila->>'saldoEsperado')::numeric;
        aprobado:=(fila->>'cantidadAprobada')::numeric;
        IF esperado IS NULL OR aprobado IS NULL OR esperado<0 OR aprobado<0 OR aprobado>9999999999.99
           OR aprobado<>round(aprobado,2) OR esperado<>round(esperado,2)
           OR nullif(btrim(fila->>'justificacion'),'') IS NULL OR nullif(btrim(fila->>'evidencia'),'') IS NULL THEN
           RAISE EXCEPTION 'Partida de ajuste incompleta';
        END IF;
        SELECT * INTO o FROM captura_inventario_fisico WHERE id=(fila->>'capturaId')::uuid AND conteo_id=p_conteo AND estado='CAPTURADO';
        IF NOT FOUND THEN RAISE EXCEPTION 'Seleccione una captura completa del inventario'; END IF;
        IF p_actor=o.responsable THEN RAISE EXCEPTION 'La autorizacion requiere un usuario distinto del contador original'; END IF;
        corte:=o.cantidad_corte;
        medido:=o.cantidad;
        articulo_uuid:=o.articulo_id;
        lote_uuid:=o.lote_id;
        IF o.tipo='ZONA_VACIA' THEN
            IF detalle_uuid IS NOT NULL THEN
                SELECT * INTO d FROM conteo_detalle WHERE id=detalle_uuid AND conteo_id=p_conteo AND ubicacion_id=o.ubicacion_id;
                IF NOT FOUND THEN RAISE EXCEPTION 'Detalle fuera de la zona vacia'; END IF;
                corte:=d.cantidad_sistema; articulo_uuid:=d.articulo_id; lote_uuid:=d.lote_id;
            ELSIF equipo_uuid IS NOT NULL THEN
                IF NOT EXISTS(SELECT FROM jsonb_array_elements(p.foto_equipos) x WHERE (x->>'id')::uuid=equipo_uuid
                    AND (x->>'ubicacion_id')::uuid=o.ubicacion_id) THEN RAISE EXCEPTION 'Equipo fuera del corte'; END IF;
                corte:=1;
            ELSE
                IF EXISTS(SELECT FROM conteo_detalle WHERE conteo_id=p_conteo AND ubicacion_id=o.ubicacion_id)
                   OR EXISTS(SELECT FROM jsonb_array_elements(p.foto_equipos) x WHERE (x->>'ubicacion_id')::uuid=o.ubicacion_id) THEN
                    RAISE EXCEPTION 'Incluya cada partida o equipo de la zona vacia';
                END IF;
                corte:=0;
            END IF;
        ELSIF o.tipo='MATERIAL' THEN
            IF detalle_uuid IS DISTINCT FROM o.detalle_id OR equipo_uuid IS NOT NULL OR o.articulo_id IS NULL OR corte IS NULL THEN
                RAISE EXCEPTION 'Identificacion o corte de material sin conciliar';
            END IF;
        ELSE
            IF equipo_uuid IS DISTINCT FROM o.equipo_id OR equipo_uuid IS NULL OR detalle_uuid IS NOT NULL THEN
                RAISE EXCEPTION 'Equipo de cierre incompatible';
            END IF;
        END IF;
        IF detalle_uuid IS NOT NULL AND equipo_uuid IS NOT NULL THEN RAISE EXCEPTION 'Seleccione material o equipo'; END IF;
        necesita_investigacion:=corte IS DISTINCT FROM medido OR o.inesperado OR o.incidencia IS NOT NULL;
        IF equipo_uuid IS NULL AND articulo_uuid IS NOT NULL THEN
            necesita_investigacion:=necesita_investigacion OR EXISTS(SELECT FROM movimiento m WHERE m.id>p.movimiento_corte
              AND m.articulo_id=articulo_uuid AND m.lote_id IS NOT DISTINCT FROM lote_uuid AND m.ubicacion_id=o.ubicacion_id);
        END IF;
        marca:=p.movimiento_corte;
        IF fila->>'investigacionId' IS NOT NULL THEN
            SELECT * INTO i FROM investigacion_conteo WHERE id=(fila->>'investigacionId')::uuid AND captura_id=o.id;
            IF NOT FOUND OR i.resolucion IS NULL THEN RAISE EXCEPTION 'Investigacion sin resolucion documentada'; END IF;
            SELECT * INTO STRICT r FROM reconteo_fisico WHERE investigacion_id=i.id;
            IF p_actor=r.responsable THEN RAISE EXCEPTION 'El segundo contador no puede autorizar su propio ajuste'; END IF;
            IF EXISTS(SELECT FROM reconteo_fisico otro JOIN investigacion_conteo inv ON inv.id=otro.investigacion_id
              WHERE inv.captura_id=o.id AND otro.registrado_en>r.registrado_en) THEN RAISE EXCEPTION 'Use el ultimo reconteo documentado'; END IF;
            medido:=r.cantidad;
            marca:=r.movimiento_corte;
        ELSIF necesita_investigacion THEN RAISE EXCEPTION 'La diferencia o movimiento posterior requiere investigacion y reconteo'; END IF;
        IF aprobado<>medido THEN RAISE EXCEPTION 'La cantidad aprobada debe coincidir con el resultado elegido'; END IF;
        movimiento_nuevo:=NULL;
        IF equipo_uuid IS NOT NULL THEN
            SELECT * INTO equipo FROM equipo_hospitalario WHERE id=equipo_uuid;
            IF NOT FOUND OR aprobado NOT IN (0,1) THEN RAISE EXCEPTION 'Equipo sin identificar'; END IF;
            actual:=CASE WHEN equipo.ubicacion_id=o.ubicacion_id THEN 1 ELSE 0 END;
            IF actual<>esperado OR actual<>aprobado THEN RAISE EXCEPTION 'Regularice la ubicacion o custodia del equipo antes del cierre'; END IF;
        ELSIF articulo_uuid IS NOT NULL THEN
            SELECT * INTO e FROM existencia WHERE articulo_id=articulo_uuid AND lote_id IS NOT DISTINCT FROM lote_uuid AND ubicacion_id=o.ubicacion_id;
            actual:=CASE WHEN FOUND THEN e.cantidad ELSE 0 END;
            IF actual<>esperado OR EXISTS(SELECT FROM movimiento m WHERE m.id>marca AND m.referencia_id IS DISTINCT FROM p_conteo
              AND m.articulo_id=articulo_uuid AND m.lote_id IS NOT DISTINCT FROM lote_uuid AND m.ubicacion_id=o.ubicacion_id) THEN
                RAISE EXCEPTION 'El saldo o los movimientos cambiaron; mantenga abierto y vuelva a conciliar';
            END IF;
            SELECT coalesce(sum(CASE WHEN m.tipo IN ('ENTRADA','DEVOLUCION_AREA','AJUSTE_POSITIVO','TRASPASO_ENTRADA')
                  THEN m.cantidad ELSE -m.cantidad END),0) INTO suma FROM movimiento m
              WHERE m.id>p.movimiento_corte AND m.id<=marca AND m.articulo_id=articulo_uuid
                AND m.lote_id IS NOT DISTINCT FROM lote_uuid AND m.ubicacion_id=o.ubicacion_id;
            conciliado:=corte+suma;
            IF conciliado IS DISTINCT FROM actual THEN RAISE EXCEPTION 'Saldo sin conciliacion con los movimientos del corte'; END IF;
            delta:=aprobado-actual;
            IF delta<>0 THEN
                INSERT INTO existencia(articulo_id,lote_id,ubicacion_id,cantidad)
                   VALUES(articulo_uuid,lote_uuid,o.ubicacion_id,aprobado)
                   ON CONFLICT ON CONSTRAINT ux_existencia DO UPDATE SET cantidad=excluded.cantidad,
                     version=existencia.version+1,actualizado_en=now();
                INSERT INTO movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
                  VALUES(CASE WHEN delta>0 THEN 'AJUSTE_POSITIVO' ELSE 'AJUSTE_NEGATIVO' END,
                    articulo_uuid,lote_uuid,o.ubicacion_id,abs(delta),aprobado,'CONTEO',p_conteo,p_actor)
                  RETURNING id INTO movimiento_nuevo;
            END IF;
            IF detalle_uuid IS NOT NULL THEN
                UPDATE conteo_detalle SET ajuste_autorizado_por=p_actor,ajuste_aplicado=(movimiento_nuevo IS NOT NULL),
                    justificacion=left(fila->>'justificacion',300) WHERE id=detalle_uuid;
            END IF;
        ELSE
            actual:=0;
            IF esperado<>0 OR aprobado<>0 THEN RAISE EXCEPTION 'Una zona vacia sin partidas requiere cero'; END IF;
        END IF;
        INSERT INTO partida_cierre_inventario(operacion_id,numero,captura_id,detalle_id,equipo_id,investigacion_id,
           saldo_previo,cantidad_aprobada,justificacion,evidencia,movimiento_id)
          VALUES(p_operacion,num,o.id,detalle_uuid,equipo_uuid,(fila->>'investigacionId')::uuid,actual,aprobado,
              fila->>'justificacion',fila->>'evidencia',movimiento_nuevo);
    END LOOP;
    IF EXISTS(SELECT FROM conteo_detalle det WHERE det.conteo_id=p_conteo AND NOT EXISTS(
        SELECT FROM partida_cierre_inventario a WHERE a.operacion_id=p_operacion AND a.detalle_id=det.id))
       OR EXISTS(SELECT FROM captura_inventario_fisico cap WHERE cap.conteo_id=p_conteo AND cap.estado='CAPTURADO'
          AND NOT EXISTS(SELECT FROM partida_cierre_inventario a WHERE a.operacion_id=p_operacion AND a.captura_id=cap.id))
       OR EXISTS(SELECT FROM jsonb_array_elements(p.foto_equipos) eq WHERE NOT EXISTS(
          SELECT FROM partida_cierre_inventario a WHERE a.operacion_id=p_operacion AND a.equipo_id=(eq->>'id')::uuid)) THEN
        RAISE EXCEPTION 'La autorizacion debe cubrir todas las partidas, zonas y series contadas';
    END IF;
    UPDATE conteo_fisico SET estado='CERRADO',cerrado_en=clock_timestamp() WHERE id=p_conteo;
    UPDATE investigacion_conteo inv SET cierre_operacion_id=p_operacion
       FROM captura_inventario_fisico cap WHERE cap.id=inv.captura_id AND cap.conteo_id=p_conteo;
    UPDATE cierre_inventario_fisico SET acta=jsonb_build_object('inventario',(SELECT to_jsonb(cf) FROM conteo_fisico cf WHERE cf.id=p_conteo),
        'operacionId',p_operacion,'autorizadoPor',p_actor,'evidencia',p_evidencia,'destinatario',p_destinatario,
        'corte',to_jsonb(p)-'solicitud',
        'partidas',(SELECT coalesce(jsonb_agg(to_jsonb(a) ORDER BY numero),'[]') FROM partida_cierre_inventario a WHERE a.operacion_id=p_operacion),
        'capturas',(SELECT coalesce(jsonb_agg(to_jsonb(cap)-'solicitud' ORDER BY registrado_en,id),'[]') FROM captura_inventario_fisico cap WHERE cap.conteo_id=p_conteo),
        'investigaciones',(SELECT coalesce(jsonb_agg(to_jsonb(inv)-'solicitud' ORDER BY solicitado_en,inv.id),'[]')
            FROM investigacion_conteo inv JOIN captura_inventario_fisico ori ON ori.id=inv.captura_id WHERE ori.conteo_id=p_conteo))
      WHERE operacion_id=p_operacion;
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,correlation_id,payload)
      SELECT 'CONTEO_FISICO',p_conteo,'almacen.inventario.cerrado',p_operacion,acta
         FROM cierre_inventario_fisico WHERE operacion_id=p_operacion;
    RETURN p_operacion;
END $$;
REVOKE ALL ON FUNCTION almacen.cerrar_inventario(uuid,uuid,uuid,text,text,jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.cerrar_inventario(uuid,uuid,uuid,text,text,jsonb) TO almacen_escritor;
CREATE OR REPLACE FUNCTION almacen.gestionar_investigacion(p_id uuid,p_accion text,p_datos jsonb,p_actor uuid)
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
        IF o.diferencia=0 AND NOT o.inesperado AND o.incidencia IS NULL
            AND NOT EXISTS(SELECT FROM movimiento mov WHERE mov.id>p.movimiento_corte
                AND mov.articulo_id=o.articulo_id AND mov.lote_id IS NOT DISTINCT FROM o.lote_id AND mov.ubicacion_id=o.ubicacion_id) THEN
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
COMMIT;
