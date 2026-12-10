\connect hsp_almacen
BEGIN;
-- Una evaluación corresponde a un solo servicio/tipo y horizonte de CU-46.
CREATE TABLE almacen.evaluacion_deficit (
    id uuid PRIMARY KEY, tipo_id uuid NOT NULL REFERENCES almacen.tipo_atencion(id),
    desde date NOT NULL, hasta date NOT NULL, entrada jsonb NOT NULL, resultado jsonb NOT NULL,
    actor uuid NOT NULL, creada_en timestamptz NOT NULL DEFAULT clock_timestamp(), vigente boolean NOT NULL DEFAULT true
);
CREATE UNIQUE INDEX ux_deficit_vigente ON almacen.evaluacion_deficit(tipo_id,desde,hasta,(entrada->>'claveTurno')) WHERE vigente;
CREATE TABLE almacen.operacion_deficit (
    id uuid PRIMARY KEY, evaluacion_id uuid NOT NULL REFERENCES almacen.evaluacion_deficit(id)
);
ALTER TABLE almacen.alerta_operativa DROP CONSTRAINT alerta_operativa_tipo_check,
    ADD CHECK(tipo IN ('VENCIMIENTO','DESABASTO','RESGUARDO','INTEGRACION','CAPACIDAD')),
    ADD COLUMN evaluacion_id uuid REFERENCES almacen.evaluacion_deficit(id),
    ADD COLUMN destino_capacidad text, ADD COLUMN sustituida_en timestamptz;
CREATE UNIQUE INDEX ux_destino_deficit ON almacen.alerta_operativa(evaluacion_id,destino_capacidad) WHERE evaluacion_id IS NOT NULL;
ALTER TABLE almacen.outbox_evento ADD COLUMN omitido_en timestamptz;

CREATE OR REPLACE VIEW almacen.seguimiento_alerta AS
SELECT a.id,a.tipo,a.clave_evento,a.ambito,a.responsable,a.creada_por,a.creada_en,a.escalar_en,a.escalada_en,
    a.acusada_en,a.resuelta_en,a.resolucion,
    coalesce((SELECT jsonb_agg(jsonb_build_object('evento',o.tipo_evento,'intentos',o.intentos,
        'ultimoError',o.ultimo_error,'publicadoEn',o.publicado_en,'siguienteIntento',o.siguiente_intento,
        'omitidoEn',o.omitido_en) ORDER BY o.ocurrido_en)
        FROM almacen.outbox_evento o WHERE o.agregado_tipo='ALERTA_OPERATIVA' AND o.agregado_id=a.id),'[]'::jsonb) avisos,
    a.evaluacion_id,a.destino_capacidad,a.sustituida_en FROM almacen.alerta_operativa a;

CREATE FUNCTION almacen.proteger_aviso_sustituido() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.sustituida_en IS NOT NULL THEN RAISE EXCEPTION 'La evaluación fue sustituida'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER proteger_aviso_sustituido BEFORE UPDATE OF acusada_en,resuelta_en ON almacen.alerta_operativa
    FOR EACH ROW EXECUTE FUNCTION almacen.proteger_aviso_sustituido();

CREATE VIEW almacen.seguimiento_deficit AS
SELECT e.*,coalesce((SELECT jsonb_agg(jsonb_build_object('id',a.id,'destino',a.destino_capacidad,'responsable',a.responsable,
    'venceEn',a.escalar_en,'acusadaEn',a.acusada_en,'escaladaEn',a.escalada_en,'resueltaEn',a.resuelta_en,
    'sustituidaEn',a.sustituida_en) ORDER BY a.destino_capacidad)
    FROM almacen.alerta_operativa a WHERE a.evaluacion_id=e.id),'[]'::jsonb) avisos FROM almacen.evaluacion_deficit e;

CREATE FUNCTION almacen.evaluar_deficit(p_operacion uuid,p_tipo uuid,p_desde date,p_hasta date,p_entrada jsonb,p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE anterior evaluacion_deficit%ROWTYPE; calculo jsonb; resultado jsonb; limitantes jsonb; destino record;
    aviso alerta_operativa%ROWTYPE; capacidad numeric; demanda integer:=(p_entrada->>'demandaPrevista')::integer;
    brecha numeric; estado text; incertidumbre text; quiebre boolean; elegido uuid;
BEGIN
    IF nullif(trim(p_entrada->>'claveTurno'),'') IS NULL OR length(p_entrada->>'claveTurno')>80
        OR demanda<0 OR (demanda IS NOT NULL AND nullif(trim(p_entrada->>'fuentePronostico'),'') IS NULL)
        OR coalesce((p_entrada->>'minutosAcuse')::integer,0)<1
        OR EXISTS(SELECT FROM unnest(ARRAY['almacen','abasto','jefatura','escalarA']) k
            WHERE nullif((p_entrada->>k)::uuid,'00000000-0000-0000-0000-000000000000'::uuid) IS NULL) THEN
        RAISE EXCEPTION 'Revisa la demanda, su fuente, los responsables y el plazo de acuse' USING ERRCODE='22023';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_operacion::text,47));
    SELECT e.* INTO anterior FROM operacion_deficit o JOIN evaluacion_deficit e ON e.id=o.evaluacion_id WHERE o.id=p_operacion;
    IF FOUND THEN
        IF (anterior.tipo_id,anterior.desde,anterior.hasta,anterior.entrada) IS DISTINCT FROM (p_tipo,p_desde,p_hasta,p_entrada)
            THEN RAISE EXCEPTION 'La operación ya identifica otra evaluación'; END IF;
        RETURN anterior.id;
    END IF;
    PERFORM 1 FROM tipo_atencion WHERE id=p_tipo FOR UPDATE;
    IF NOT FOUND THEN RAISE no_data_found; END IF;
    calculo:=estimar_capacidad(p_tipo,p_desde,p_hasta);
    capacidad:=(calculo->>'capacidad')::numeric;
    brecha:=CASE WHEN demanda IS NOT NULL AND capacidad IS NOT NULL THEN greatest(demanda-capacidad,0) END;
    SELECT coalesce(bool_or((i->>'ordinario')::numeric=0),false),
        coalesce(jsonb_agg(jsonb_build_object('articuloId',i->'articulo_id','clave',i->'clave',
            'unidadBase',i->'unidad_base','saldoOrdinario',i->'ordinario','saldoAlternativo',i->'contingencia',
            'fechaEstimadaReposicion',entrega.fecha) ORDER BY i->>'clave'),'[]')
    INTO quiebre,limitantes FROM jsonb_array_elements(calculo->'insumos') i
    LEFT JOIN LATERAL (
        SELECT min(e.prevista_para) fecha FROM entrega_prevista e JOIN entrega_prevista_detalle d ON d.entrega_id=e.id
        WHERE d.articulo_id=(i->>'articulo_id')::uuid AND e.estado IN ('PENDIENTE','PARCIAL') AND e.prevista_para>=statement_timestamp()
          AND d.cantidad>coalesce((SELECT sum(m.cantidad) FROM recepcion r JOIN movimiento m
            ON m.referencia_tipo='RECEPCION' AND m.referencia_id=r.id AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA')
            WHERE r.entrega_prevista_id=e.id AND m.articulo_id=d.articulo_id),0)
    ) entrega ON true WHERE (calculo->'limitantes') ? (i->>'clave') OR (i->>'ordinario')::numeric=0;

    incertidumbre:=nullif(concat_ws(', ',calculo->>'motivo',CASE WHEN demanda IS NULL THEN 'SIN_PRONOSTICO' END),'');
    estado:=CASE WHEN quiebre THEN 'QUIEBRE' WHEN brecha>0 THEN 'DEFICIT'
        WHEN incertidumbre IS NOT NULL THEN 'INCIERTA' ELSE 'CUBIERTA' END;
    resultado:=jsonb_build_object('estado',estado,'servicioId',calculo->'servicioId','tipoAtencionId',p_tipo,
        'desde',p_desde,'hasta',p_hasta,'claveTurno',p_entrada->'claveTurno','corte',calculo->'corte','fichaId',calculo->'fichaId','unidadAtencion',calculo->'unidadAtencion',
        'demandaPrevista',demanda,'fuentePronostico',p_entrada->'fuentePronostico','capacidad',capacidad,
        'brecha',brecha,'capacidadContingencia',calculo->'capacidadContingencia','limitantes',limitantes,'incertidumbre',incertidumbre);
    SELECT * INTO anterior FROM evaluacion_deficit WHERE tipo_id=p_tipo AND desde=p_desde AND hasta=p_hasta
        AND entrada->>'claveTurno'=p_entrada->>'claveTurno' AND vigente FOR UPDATE;
    IF FOUND AND anterior.entrada=p_entrada AND (anterior.resultado-'corte')=(resultado-'corte') THEN
        elegido:=anterior.id;
    ELSE
        IF anterior.id IS NOT NULL THEN
            UPDATE evaluacion_deficit SET vigente=false WHERE id=anterior.id;
            UPDATE alerta_operativa SET sustituida_en=clock_timestamp() WHERE evaluacion_id=anterior.id;
            UPDATE outbox_evento o SET omitido_en=clock_timestamp() FROM alerta_operativa a
                WHERE a.evaluacion_id=anterior.id AND o.agregado_tipo='ALERTA_OPERATIVA' AND o.agregado_id=a.id
                AND o.publicado_en IS NULL AND o.omitido_en IS NULL;
        END IF;
        elegido:=p_operacion;
        INSERT INTO evaluacion_deficit(id,tipo_id,desde,hasta,entrada,resultado,actor)
            VALUES(elegido,p_tipo,p_desde,p_hasta,p_entrada,resultado,p_actor);
        IF estado<>'CUBIERTA' THEN
            FOR destino IN SELECT * FROM (VALUES ('ALMACEN','almacen'),('ABASTO','abasto'),('JEFATURA_SERVICIO','jefatura')) d(rol,campo) LOOP
                INSERT INTO alerta_operativa(tipo,clave_evento,ambito,responsable,creada_por,escalar_en,evaluacion_id,destino_capacidad)
                    VALUES('CAPACIDAD',elegido::text||'/'||destino.rol,calculo->>'servicioId',
                        (p_entrada->>destino.campo)::uuid,p_actor,clock_timestamp()+make_interval(mins=>(p_entrada->>'minutosAcuse')::integer),
                        elegido,destino.rol) RETURNING * INTO aviso;
                INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,correlation_id,payload)
                    VALUES('ALERTA_OPERATIVA',aviso.id,'AlertaAbierta',elegido,to_jsonb(aviso)||jsonb_build_object(
                        'evaluacion',resultado,'destinatarioId',aviso.responsable,'escalarA',p_entrada->'escalarA'));
            END LOOP;
        END IF;
    END IF;
    INSERT INTO operacion_deficit(id,evaluacion_id) VALUES(p_operacion,elegido);
    RETURN elegido;
END $$;

CREATE OR REPLACE FUNCTION almacen.escalar_alertas() RETURNS void LANGUAGE sql SET search_path=almacen,pg_temp AS $$
    WITH pendientes AS (
        UPDATE alerta_operativa SET escalada_en=now() WHERE escalar_en<=now() AND escalada_en IS NULL AND resuelta_en IS NULL
            AND sustituida_en IS NULL AND (tipo<>'CAPACIDAD' OR acusada_en IS NULL) RETURNING *
    )
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,correlation_id,payload)
        SELECT 'ALERTA_OPERATIVA',p.id,'AlertaCriticaEscalada',p.evaluacion_id,
            CASE WHEN e.id IS NULL THEN to_jsonb(p) ELSE to_jsonb(p)||jsonb_build_object('evaluacion',e.resultado,
                'destinatarioId',e.entrada->'escalarA','escalarA',e.entrada->'escalarA') END
        FROM pendientes p LEFT JOIN evaluacion_deficit e ON e.id=p.evaluacion_id
$$;

CREATE OR REPLACE VIEW almacen.supervision_integracion AS
SELECT o.id,o.agregado_tipo,o.agregado_id,coalesce(o.payload->>'folio',o.payload->>'clave_evento',o.agregado_id::text) folio,
    o.tipo_evento,o.correlation_id,o.ocurrido_en,o.publicado_en,o.intentos,o.ultimo_error,o.siguiente_intento,o.escalado_en,
    CASE WHEN o.publicado_en IS NOT NULL THEN 'ENTREGADO' WHEN o.omitido_en IS NOT NULL THEN 'SUSTITUIDO'
        WHEN o.escalado_en IS NOT NULL THEN 'ESCALADO' WHEN o.ultimo_error IS NOT NULL THEN 'ERROR' ELSE 'PENDIENTE' END estado,
    coalesce((SELECT jsonb_agg(to_jsonb(i)-'evento_id' ORDER BY i.numero) FROM almacen.intento_integracion i
        WHERE i.evento_id=o.id),'[]'::jsonb) historial
FROM almacen.outbox_evento o;

GRANT SELECT ON almacen.seguimiento_deficit TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.evaluar_deficit(uuid,uuid,date,date,jsonb,uuid) FROM PUBLIC;
DO $$ BEGIN IF EXISTS(SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
    GRANT SELECT ON almacen.evaluacion_deficit TO almacen_escritor;
    GRANT EXECUTE ON FUNCTION almacen.evaluar_deficit(uuid,uuid,date,date,jsonb,uuid) TO almacen_escritor;
END IF; END $$;
COMMIT;
