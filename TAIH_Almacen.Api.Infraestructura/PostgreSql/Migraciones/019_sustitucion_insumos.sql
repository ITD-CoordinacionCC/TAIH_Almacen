BEGIN;

-- Catalogo administrado por Almacen. Las cantidades se comparan en unidades base.
CREATE TABLE almacen.equivalencia_insumo (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    articulo_original_id uuid NOT NULL REFERENCES almacen.articulo(id),
    presentacion_sustituta_id uuid NOT NULL REFERENCES almacen.presentacion_articulo(id),
    unidades_originales_por_presentacion numeric(14,4) NOT NULL
        CHECK (unidades_originales_por_presentacion > 0),
    requiere_dictamen boolean NOT NULL,
    vigente_desde timestamptz NOT NULL DEFAULT now(),
    vigente_hasta timestamptz,
    aprobado_por uuid NOT NULL,
    CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde)
);

CREATE INDEX ix_equivalencia_insumo_original
    ON almacen.equivalencia_insumo (articulo_original_id, presentacion_sustituta_id, vigente_desde);

CREATE TABLE almacen.propuesta_sustitucion (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    partida_id uuid NOT NULL REFERENCES almacen.requisicion_detalle(id),
    equivalencia_id uuid NOT NULL REFERENCES almacen.equivalencia_insumo(id),
    cantidad_presentaciones numeric(12,2) NOT NULL CHECK (cantidad_presentaciones > 0),
    cantidad_original_equivalente numeric(12,2) NOT NULL CHECK (cantidad_original_equivalente > 0),
    requiere_dictamen boolean NOT NULL,
    propuesta_por uuid NOT NULL,
    propuesta_en timestamptz NOT NULL DEFAULT now(),
    conformidad_area boolean,
    conformidad_por uuid,
    conformidad_en timestamptz,
    motivo_area text,
    dictamen boolean,
    dictamen_por uuid,
    dictamen_en timestamptz,
    motivo_dictamen text,
    CHECK ((conformidad_area IS NULL AND conformidad_por IS NULL AND conformidad_en IS NULL)
        OR (conformidad_area IS NOT NULL AND conformidad_por IS NOT NULL AND conformidad_en IS NOT NULL)),
    CHECK ((dictamen IS NULL AND dictamen_por IS NULL AND dictamen_en IS NULL)
        OR (dictamen IS NOT NULL AND dictamen_por IS NOT NULL AND dictamen_en IS NOT NULL
            AND requiere_dictamen AND conformidad_area IS TRUE)),
    CHECK (conformidad_area IS DISTINCT FROM false OR COALESCE(length(btrim(motivo_area)), 0) > 0),
    CHECK (dictamen IS DISTINCT FROM false OR COALESCE(length(btrim(motivo_dictamen)), 0) > 0)
);

CREATE INDEX ix_propuesta_sustitucion_partida ON almacen.propuesta_sustitucion (partida_id);


-- Snapshot of the approved conversion prevents later catalog changes from modifying a proposal.
ALTER TABLE almacen.propuesta_sustitucion
    ADD COLUMN articulo_sustituto_id uuid NOT NULL REFERENCES almacen.articulo(id),
    ADD COLUMN cantidad_base_sustituta numeric(12,2) NOT NULL CHECK (cantidad_base_sustituta > 0),
    ADD COLUMN evidencia_area text,
    ADD COLUMN evidencia_dictamen text;

CREATE FUNCTION almacen.proponer_sustitucion(p_partida uuid, p_equivalencia uuid, p_cantidad numeric, p_actor uuid)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE
    requisicion uuid;
    estado_solicitud text;
    original uuid;
    faltante numeric;
    equivalente record;
    cantidad_original numeric;
    cantidad_sustituta numeric;
    propuesta uuid;
BEGIN
    IF p_actor IS NULL OR p_cantidad IS NULL OR p_cantidad <= 0 OR p_cantidad <> trunc(p_cantidad) THEN
        RAISE EXCEPTION 'Indique responsable y una cantidad entera de presentaciones';
    END IF;
    SELECT requisicion_id INTO requisicion FROM almacen.requisicion_detalle WHERE id=p_partida;
    SELECT estado INTO estado_solicitud FROM almacen.requisicion_interna WHERE id=requisicion FOR UPDATE;
    IF estado_solicitud IS NULL OR estado_solicitud NOT IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL') THEN
        RAISE EXCEPTION 'La partida debe pertenecer a una solicitud autorizada';
    END IF;
    SELECT articulo_id,cantidad_autorizada-cantidad_surtida-COALESCE((to_jsonb(d)->>'cantidad_cerrada')::numeric,0) INTO original,faltante
    FROM almacen.requisicion_detalle d WHERE id=p_partida FOR UPDATE;

    SELECT eq.*,p.articulo_id AS sustituto,p.unidades_base INTO equivalente
    FROM almacen.equivalencia_insumo eq
    JOIN almacen.presentacion_articulo p ON p.id=eq.presentacion_sustituta_id
    JOIN almacen.articulo a ON a.id=p.articulo_id AND a.activo
    WHERE eq.id=p_equivalencia AND eq.articulo_original_id=original AND p.articulo_id<>original
      AND eq.vigente_desde<=now() AND (eq.vigente_hasta IS NULL OR eq.vigente_hasta>now());
    IF NOT FOUND THEN RAISE EXCEPTION 'No existe una equivalencia aprobada y vigente'; END IF;

    SELECT faltante - COALESCE(sum(r.cantidad),0) INTO faltante
    FROM almacen.reserva_inventario r WHERE r.requisicion_detalle_id=p_partida AND r.estado='ACTIVA';
    cantidad_original := p_cantidad * equivalente.unidades_originales_por_presentacion;
    cantidad_sustituta := p_cantidad * equivalente.unidades_base;
    IF faltante IS NULL OR cantidad_original>faltante OR
       cantidad_original>9999999999.99 OR cantidad_sustituta>9999999999.99 OR
       round(cantidad_original,2)<>cantidad_original THEN
        RAISE EXCEPTION 'La equivalencia supera el faltante o la precision admitida';
    END IF;

    INSERT INTO almacen.propuesta_sustitucion(partida_id,equivalencia_id,cantidad_presentaciones,
        cantidad_original_equivalente,requiere_dictamen,propuesta_por,articulo_sustituto_id,cantidad_base_sustituta)
    VALUES(p_partida,p_equivalencia,p_cantidad,cantidad_original,equivalente.requiere_dictamen,
        p_actor,equivalente.sustituto,cantidad_sustituta) RETURNING id INTO propuesta;
    RETURN propuesta;
END $$;

CREATE FUNCTION almacen.decidir_sustitucion(
    p_id uuid,p_actor uuid,p_etapa text,p_aceptada boolean,p_evidencia text,p_motivo text
) RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE
    propuesta almacen.propuesta_sustitucion%ROWTYPE;
BEGIN
    IF p_actor IS NULL OR p_aceptada IS NULL OR nullif(btrim(p_evidencia),'') IS NULL OR
        length(p_evidencia)>500 OR length(p_motivo)>500 OR
        (NOT p_aceptada AND nullif(btrim(p_motivo),'') IS NULL) THEN
        RAISE EXCEPTION 'Indique evidencia y motivo cuando se rechace';
    END IF;
    SELECT * INTO propuesta FROM almacen.propuesta_sustitucion WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;
    IF p_etapa='AREA' AND propuesta.conformidad_area IS NULL THEN
        UPDATE almacen.propuesta_sustitucion SET conformidad_area=p_aceptada,conformidad_por=p_actor,
            conformidad_en=now(),motivo_area=p_motivo,evidencia_area=p_evidencia WHERE id=p_id
        RETURNING * INTO propuesta;
    ELSIF p_etapa='DICTAMEN' AND propuesta.conformidad_area IS TRUE AND
        propuesta.requiere_dictamen AND propuesta.dictamen IS NULL THEN
        UPDATE almacen.propuesta_sustitucion SET dictamen=p_aceptada,dictamen_por=p_actor,
            dictamen_en=now(),motivo_dictamen=p_motivo,evidencia_dictamen=p_evidencia WHERE id=p_id
        RETURNING * INTO propuesta;
    ELSE
        RAISE EXCEPTION 'La etapa no corresponde al estado de la propuesta';
    END IF;
    RETURN CASE WHEN propuesta.conformidad_area IS FALSE OR propuesta.dictamen IS FALSE THEN 'RECHAZADA'
        WHEN propuesta.conformidad_area IS NULL THEN 'PENDIENTE_DE_CONFORMIDAD'
        WHEN propuesta.requiere_dictamen AND propuesta.dictamen IS NULL THEN 'PENDIENTE_DE_VALIDACION'
        ELSE 'AUTORIZADA' END;
END $$;

REVOKE ALL ON FUNCTION almacen.proponer_sustitucion(uuid,uuid,numeric,uuid),
    almacen.decidir_sustitucion(uuid,uuid,text,boolean,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.proponer_sustitucion(uuid,uuid,numeric,uuid),
    almacen.decidir_sustitucion(uuid,uuid,text,boolean,text,text) TO almacen_escritor;
GRANT SELECT ON almacen.equivalencia_insumo, almacen.propuesta_sustitucion TO almacen_lector,almacen_escritor;


ALTER TABLE almacen.propuesta_sustitucion
    ADD COLUMN salida_id uuid UNIQUE REFERENCES almacen.salida(id),
    ADD COLUMN existencia_surtida_id uuid REFERENCES almacen.existencia(id);

CREATE UNIQUE INDEX ux_sustitucion_activa_por_partida
ON almacen.propuesta_sustitucion(partida_id)
WHERE salida_id IS NULL AND conformidad_area IS DISTINCT FROM false AND dictamen IS DISTINCT FROM false;

CREATE FUNCTION almacen.surtir_sustitucion(p_id uuid,p_operacion uuid,p_existencia uuid,p_actor uuid)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE
    propuesta almacen.propuesta_sustitucion%ROWTYPE;
    solicitud almacen.requisicion_interna%ROWTYPE;
    partida almacen.requisicion_detalle%ROWTYPE;
    stock almacen.existencia%ROWTYPE;
    libre numeric;
    reservado_original numeric;
    folio_salida text;
    saldo numeric;
    folio_resultado jsonb;
BEGIN
    IF p_actor IS NULL OR p_operacion IS NULL OR p_existencia IS NULL THEN
        RAISE EXCEPTION 'Identifique operacion, ubicacion y operador';
    END IF;
    SELECT s.* INTO solicitud FROM almacen.requisicion_interna s
    JOIN almacen.requisicion_detalle d ON d.requisicion_id=s.id
    JOIN almacen.propuesta_sustitucion p ON p.partida_id=d.id
    WHERE p.id=p_id FOR UPDATE OF s;
    IF NOT FOUND THEN RETURN NULL; END IF;
    SELECT * INTO STRICT propuesta FROM almacen.propuesta_sustitucion WHERE id=p_id FOR UPDATE;
    SELECT * INTO STRICT partida FROM almacen.requisicion_detalle WHERE id=propuesta.partida_id FOR UPDATE;
    IF propuesta.salida_id IS NOT NULL THEN
        IF propuesta.salida_id <> p_operacion OR propuesta.existencia_surtida_id <> p_existencia THEN
            RAISE EXCEPTION 'La sustitucion ya se despacho con otros datos';
        END IF;
        SELECT detalle INTO folio_resultado FROM almacen.bitacora
        WHERE entidad='salida' AND entidad_id=p_operacion AND accion='SUSTITUCION_DESPACHADA';
        RETURN folio_resultado;
    END IF;

    IF solicitud.estado NOT IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL')
       OR propuesta.conformidad_area IS DISTINCT FROM true
       OR (propuesta.requiere_dictamen AND propuesta.dictamen IS DISTINCT FROM true) THEN
        RAISE EXCEPTION 'La sustitucion requiere conformidad, dictamen cuando aplique y solicitud abierta';
    END IF;
    SELECT COALESCE(sum(cantidad),0) INTO reservado_original FROM almacen.reserva_inventario
    WHERE requisicion_detalle_id=partida.id AND estado='ACTIVA';
    IF COALESCE(partida.cantidad_autorizada,0)-partida.cantidad_surtida-reservado_original-COALESCE((to_jsonb(partida)->>'cantidad_cerrada')::numeric,0)
       < propuesta.cantidad_original_equivalente THEN
        RAISE EXCEPTION 'El faltante original ya fue cubierto o reservado';
    END IF;
    SELECT * INTO stock FROM almacen.existencia WHERE id=p_existencia FOR UPDATE;
    IF NOT FOUND OR stock.articulo_id<>propuesta.articulo_sustituto_id THEN
        RAISE EXCEPTION 'La existencia elegida no corresponde al sustituto aprobado';
    END IF;
    SELECT e.disponible INTO libre FROM almacen.v_existencia_disponible e
    JOIN almacen.ubicacion u ON u.id=e.ubicacion_id AND u.activo AND u.almacen='CENTRAL'
    JOIN almacen.articulo a ON a.id=e.articulo_id AND a.tipo<>'EQUIPO'
    LEFT JOIN almacen.lote l ON l.id=e.lote_id
    WHERE e.id=stock.id AND (NOT a.controla_lote OR l.id IS NOT NULL)
      AND (l.caducidad IS NULL OR l.caducidad>
           COALESCE((solicitud.requerida_para AT TIME ZONE 'America/Mexico_City')::date,CURRENT_DATE));
    IF COALESCE(libre,0)<propuesta.cantidad_base_sustituta THEN
        RAISE EXCEPTION 'Saldo elegible insuficiente para el sustituto';
    END IF;

    folio_salida := upper(left('SAL-' || replace(p_operacion::text,'-',''),20));
    INSERT INTO almacen.salida(id,folio,tipo,requisicion_id,area_destino_id,entregado_por)
    VALUES(p_operacion,folio_salida,'SURTIMIENTO',solicitud.id,solicitud.area_solicitante_id,p_actor);
    INSERT INTO almacen.salida_detalle(salida_id,articulo_id,lote_id,ubicacion_id,cantidad)
    VALUES(p_operacion,stock.articulo_id,stock.lote_id,stock.ubicacion_id,propuesta.cantidad_base_sustituta);
    UPDATE almacen.existencia SET cantidad=cantidad-propuesta.cantidad_base_sustituta,
        version=version+1,actualizado_en=now() WHERE id=stock.id RETURNING cantidad INTO saldo;
    INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,
        referencia_tipo,referencia_id,usuario_id)
    VALUES('SALIDA',stock.articulo_id,stock.lote_id,stock.ubicacion_id,propuesta.cantidad_base_sustituta,
        saldo,'SALIDA',p_operacion,p_actor);
    UPDATE almacen.requisicion_detalle SET cantidad_surtida=cantidad_surtida+propuesta.cantidad_original_equivalente
    WHERE id=partida.id;
    UPDATE almacen.requisicion_interna SET estado=CASE WHEN EXISTS(
        SELECT 1 FROM almacen.requisicion_detalle WHERE requisicion_id=solicitud.id
        AND (cantidad_autorizada>cantidad_surtida OR COALESCE((to_jsonb(requisicion_detalle)->>'cantidad_cerrada')::numeric,0)>0)) THEN 'SURTIDA_PARCIAL' ELSE 'SURTIDA' END WHERE id=solicitud.id;
    UPDATE almacen.propuesta_sustitucion SET salida_id=p_operacion,existencia_surtida_id=stock.id WHERE id=p_id;

    folio_resultado:=jsonb_build_object('folioSalida',folio_salida,'folioSolicitud',solicitud.folio,
        'propuestaId',p_id,'cantidadOriginalEquivalente',propuesta.cantidad_original_equivalente,
        'cantidadSustituta',propuesta.cantidad_base_sustituta,
        'claveOriginal',(SELECT clave FROM almacen.articulo WHERE id=partida.articulo_id),
        'claveSustituta',(SELECT clave FROM almacen.articulo WHERE id=stock.articulo_id));
    INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
    VALUES(p_actor,'SUSTITUCION_DESPACHADA','salida',p_operacion,folio_resultado);
    RETURN folio_resultado;
END $$;

REVOKE ALL ON FUNCTION almacen.surtir_sustitucion(uuid,uuid,uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.surtir_sustitucion(uuid,uuid,uuid,uuid) TO almacen_escritor;

COMMIT;