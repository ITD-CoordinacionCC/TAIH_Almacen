\connect hsp_almacen
BEGIN;

-- Una ficha por incidencia; el folio de compra y su seguimiento corresponden a CU-34.
CREATE TABLE almacen.propuesta_reposicion (
    alerta_id uuid PRIMARY KEY REFERENCES almacen.alerta_inventario(id),
    articulo_id uuid NOT NULL REFERENCES almacen.articulo(id),
    evaluacion jsonb NOT NULL,
    evaluada_en timestamptz NOT NULL DEFAULT now(),
    evaluada_por uuid NOT NULL,
    cerrada_en timestamptz
);
CREATE UNIQUE INDEX ux_reposicion_vigente ON almacen.propuesta_reposicion(articulo_id) WHERE cerrada_en IS NULL;

CREATE FUNCTION almacen.evaluar_desabasto(p_clave text, p_considerar_entradas boolean)
RETURNS TABLE(articulo_id uuid, clave text, unidad_medida text, minimo numeric, punto_reorden numeric,
    maximo numeric, libre numeric, demanda_sin_reserva numeric, esperada numeric, referencias text[],
    pendientes_autorizacion text[], consumo_reciente numeric, consumo_previo numeric, corte timestamptz,
    bajo_reorden boolean, cantidad_sugerida numeric)
LANGUAGE sql STABLE SET search_path=almacen,public AS $$
    WITH articulos AS (
        SELECT a.* FROM articulo a WHERE a.activo AND a.tipo <> 'EQUIPO' AND (p_clave IS NULL OR a.clave=p_clave)
    ), saldos AS (
        SELECT v.articulo_id,sum(v.disponible) libre FROM v_existencia_disponible v
        JOIN articulos a ON a.id=v.articulo_id GROUP BY v.articulo_id
    ), demanda AS (
        SELECT d.articulo_id,
            sum(greatest(d.cantidad_autorizada-d.cantidad_surtida-coalesce(r.reservada,0),0)) demanda,
            array_agg(i.folio ORDER BY i.folio) FILTER (WHERE d.cantidad_autorizada IS NULL) faltantes
        FROM requisicion_detalle d JOIN articulos a ON a.id=d.articulo_id
        JOIN requisicion_interna i ON i.id=d.requisicion_id
        LEFT JOIN LATERAL (SELECT sum(ri.cantidad) reservada FROM reserva_inventario ri
            WHERE ri.requisicion_detalle_id=d.id AND ri.estado='ACTIVA') r ON true
        WHERE i.estado IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL') GROUP BY d.articulo_id
    ), acreditadas AS (
        SELECT r.entrega_prevista_id,m.articulo_id,sum(m.cantidad) cantidad
        FROM movimiento m JOIN recepcion r ON m.referencia_tipo='RECEPCION' AND m.referencia_id=r.id
        JOIN articulos a ON a.id=m.articulo_id
        WHERE r.entrega_prevista_id IS NOT NULL AND m.tipo IN ('ENTRADA','TRASPASO_ENTRADA')
        GROUP BY r.entrega_prevista_id,m.articulo_id
    ), pendientes AS (
        SELECT d.articulo_id,e.referencia,greatest(d.cantidad-coalesce(c.cantidad,0),0) pendiente
        FROM entrega_prevista_detalle d JOIN entrega_prevista e ON e.id=d.entrega_id
        JOIN articulos a ON a.id=d.articulo_id
        LEFT JOIN acreditadas c ON c.entrega_prevista_id=e.id AND c.articulo_id=d.articulo_id
        WHERE e.estado IN ('PENDIENTE','PARCIAL')
    ), entregas AS (
        SELECT p.articulo_id,sum(p.pendiente) esperada,array_agg(p.referencia::text ORDER BY p.referencia) referencias
        FROM pendientes p WHERE p.pendiente>0 GROUP BY p.articulo_id
    ), historial AS (
        SELECT c.articulo_id,
            sum(c.cantidad) FILTER (WHERE c.ocurrido_en>=now()-interval '30 days') reciente,
            sum(c.cantidad) FILTER (WHERE c.ocurrido_en<now()-interval '30 days') previo
        FROM consumo_reportado c JOIN articulos a ON a.id=c.articulo_id
        WHERE c.ocurrido_en>=now()-interval '60 days' AND c.ocurrido_en<=now() GROUP BY c.articulo_id
    ), base AS (
        SELECT a.id,a.clave::text,a.unidad_medida::text,a.stock_minimo,a.punto_reorden,a.stock_maximo,
            coalesce(s.libre,0) libre,coalesce(d.demanda,0) demanda,coalesce(e.esperada,0) esperada,
            coalesce(e.referencias,'{}'::text[]) referencias,coalesce(d.faltantes,'{}'::text[]) faltantes,
            h.reciente,h.previo
        FROM articulos a LEFT JOIN saldos s ON s.articulo_id=a.id LEFT JOIN demanda d ON d.articulo_id=a.id
        LEFT JOIN entregas e ON e.articulo_id=a.id LEFT JOIN historial h ON h.articulo_id=a.id
    )
    SELECT b.*,now(),b.libre-b.demanda<=b.punto_reorden,
        CASE WHEN b.stock_maximo IS NULL OR cardinality(b.faltantes)>0 THEN NULL
             WHEN b.libre-b.demanda>b.punto_reorden THEN 0
             ELSE greatest(0,b.stock_maximo+b.demanda-b.libre-CASE WHEN p_considerar_entradas THEN b.esperada ELSE 0 END) END
    FROM base b ORDER BY b.clave
$$;

CREATE FUNCTION almacen.proponer_reposicion(p_clave text,p_considerar_entradas boolean,p_usuario uuid)
RETURNS jsonb LANGUAGE plpgsql SET search_path=almacen,public AS $$
DECLARE articulo_actual uuid; evaluacion record; alerta uuid; ficha jsonb;
BEGIN
    SELECT id INTO articulo_actual FROM articulo WHERE clave=p_clave FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Artículo inexistente' USING ERRCODE='P0002'; END IF;
    SELECT * INTO evaluacion FROM evaluar_desabasto(p_clave,p_considerar_entradas);
    SELECT alerta_id INTO alerta FROM propuesta_reposicion WHERE articulo_id=articulo_actual AND cerrada_en IS NULL;
    IF evaluacion.articulo_id IS NULL OR NOT evaluacion.bajo_reorden THEN
        IF alerta IS NOT NULL THEN
            UPDATE propuesta_reposicion SET cerrada_en=now() WHERE alerta_id=alerta;
            UPDATE alerta_inventario SET atendida_en=now(),atendida_por=p_usuario WHERE id=alerta AND atendida_en IS NULL;
        END IF;
        RETURN jsonb_build_object('bajoReorden',false,'alertaId',null,'cantidadSugerida',evaluacion.cantidad_sugerida);
    END IF;
    ficha:=to_jsonb(evaluacion)||jsonb_build_object('considerarEntradas',p_considerar_entradas);
    IF alerta IS NULL THEN
        INSERT INTO alerta_inventario(articulo_id,tipo,detalle)
            VALUES(articulo_actual,'PUNTO_REORDEN','CU-33: cobertura en el punto de reorden o por debajo')
            RETURNING id INTO alerta;
        INSERT INTO propuesta_reposicion(alerta_id,articulo_id,evaluacion,evaluada_por)
            VALUES(alerta,articulo_actual,ficha,p_usuario);
    ELSE
        UPDATE propuesta_reposicion SET evaluacion=ficha,evaluada_en=now(),evaluada_por=p_usuario WHERE alerta_id=alerta;
    END IF;
    RETURN jsonb_build_object('bajoReorden',true,'alertaId',alerta,'cantidadSugerida',evaluacion.cantidad_sugerida);
END $$;

GRANT SELECT ON almacen.requisicion_interna, almacen.requisicion_detalle, almacen.reserva_inventario,
    almacen.consumo_reportado, almacen.movimiento, almacen.recepcion TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.evaluar_desabasto(text,boolean), almacen.proponer_reposicion(text,boolean,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.evaluar_desabasto(text,boolean) TO almacen_lector;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        GRANT SELECT,INSERT,UPDATE ON almacen.propuesta_reposicion TO almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.evaluar_desabasto(text,boolean), almacen.proponer_reposicion(text,boolean,uuid) TO almacen_escritor;
    END IF;
END $$;
COMMIT;
