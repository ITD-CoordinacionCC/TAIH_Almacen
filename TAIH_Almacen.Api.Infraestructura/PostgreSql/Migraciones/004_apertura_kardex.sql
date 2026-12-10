\connect hsp_almacen
BEGIN;
CREATE TABLE almacen.acta_apertura (
    id uuid PRIMARY KEY,
    folio text NOT NULL,
    corte timestamptz NOT NULL,
    total_acta numeric NOT NULL,
    partidas jsonb NOT NULL,
    errores text[] NOT NULL,
    importado_por uuid NOT NULL,
    importado_en timestamptz NOT NULL DEFAULT now(),
    confirmado_por uuid,
    confirmado_en timestamptz
);
CREATE UNIQUE INDEX apertura_folio_confirmado ON almacen.acta_apertura(folio)
    WHERE confirmado_en IS NOT NULL;

ALTER TABLE almacen.movimiento ADD COLUMN compensa_id bigint REFERENCES almacen.movimiento(id);
CREATE INDEX movimiento_serie_corte ON almacen.movimiento(articulo_id, ubicacion_id, lote_id, ocurrido_en, id);

CREATE FUNCTION almacen.errores_apertura(p_partidas jsonb, p_total numeric)
RETURNS text[] LANGUAGE sql STABLE SET search_path=almacen,public AS $$
    WITH filas AS (
        SELECT p.*, count(*) OVER (PARTITION BY articulo, ubicacion, lote) AS repeticiones
        FROM jsonb_to_recordset(p_partidas) AS p(articulo text, ubicacion text, lote text, cantidad numeric, conteo numeric)
    ), errores AS (
        SELECT concat_ws('/', f.articulo, f.ubicacion, f.lote) || ': ' || motivo AS error
        FROM filas f LEFT JOIN articulo a ON a.clave=f.articulo
        LEFT JOIN ubicacion u ON u.clave=f.ubicacion
        LEFT JOIN lote l ON l.articulo_id=a.id AND l.lote=f.lote
        CROSS JOIN LATERAL unnest(ARRAY[
            CASE WHEN f.repeticiones>1 THEN 'partida duplicada' END,
            CASE WHEN a.id IS NULL OR NOT a.activo OR a.tipo='EQUIPO' THEN 'artículo inválido' END,
            CASE WHEN u.id IS NULL OR NOT u.activo THEN 'ubicación inválida' END,
            CASE WHEN (a.controla_lote AND f.lote IS NULL) OR (f.lote IS NOT NULL AND l.id IS NULL)
                 THEN 'lote inválido' END,
            CASE WHEN f.cantidad IS NULL OR f.cantidad<0 OR f.cantidad>9999999999.99 OR round(f.cantidad,2)<>f.cantidad
                 THEN 'cantidad inválida' END,
            CASE WHEN f.conteo IS NULL OR f.cantidad IS DISTINCT FROM f.conteo THEN 'diferencia con conteo' END,
            CASE WHEN EXISTS (SELECT FROM existencia e WHERE e.articulo_id=a.id AND e.ubicacion_id=u.id AND e.lote_id IS NOT DISTINCT FROM l.id)
                   OR EXISTS (SELECT FROM movimiento m WHERE m.articulo_id=a.id AND m.ubicacion_id=u.id AND m.lote_id IS NOT DISTINCT FROM l.id)
                 THEN 'serie con inventario previo' END
        ]) AS motivos(motivo)
        WHERE motivo IS NOT NULL
        UNION ALL SELECT 'total distinto del acta' WHERE p_total IS DISTINCT FROM (SELECT sum(cantidad) FROM filas)
    )
    SELECT ARRAY(SELECT DISTINCT error FROM errores ORDER BY error);
$$;

CREATE FUNCTION almacen.revisar_apertura(p_id uuid, p_folio text, p_corte timestamptz, p_total numeric, p_partidas jsonb, p_usuario uuid)
RETURNS almacen.acta_apertura LANGUAGE plpgsql SET search_path=almacen,public AS $$
DECLARE acta acta_apertura;
BEGIN
    INSERT INTO acta_apertura(id,folio,corte,total_acta,partidas,errores,importado_por)
    VALUES(p_id,p_folio,p_corte,p_total,p_partidas,errores_apertura(p_partidas,p_total),p_usuario)
    ON CONFLICT(id) DO NOTHING;
    SELECT * INTO STRICT acta FROM acta_apertura WHERE id=p_id;
    IF (acta.folio,acta.corte,acta.total_acta,acta.partidas,acta.importado_por)
       IS DISTINCT FROM (p_folio,p_corte,p_total,p_partidas,p_usuario) THEN
        RAISE EXCEPTION 'El identificador ya pertenece a otra importación';
    END IF;
    RETURN acta;
END $$;

CREATE FUNCTION almacen.confirmar_apertura(p_id uuid, p_usuario uuid)
RETURNS almacen.acta_apertura LANGUAGE plpgsql SET search_path=almacen,public AS $$
DECLARE acta acta_apertura; fila record; saldo numeric;
BEGIN
    SELECT * INTO acta FROM acta_apertura WHERE id=p_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Acta inexistente' USING ERRCODE='P0002'; END IF;
    IF acta.confirmado_en IS NOT NULL THEN RETURN acta; END IF;
    IF cardinality(acta.errores)>0 THEN RAISE EXCEPTION 'El acta tiene diferencias pendientes'; END IF;
    IF acta.corte>now() THEN RAISE EXCEPTION 'La fecha de corte es futura'; END IF;
    -- La apertura es excepcional: estabilizar los catálogos y el inventario durante la conciliación.
    LOCK TABLE articulo, ubicacion, lote IN SHARE MODE;
    LOCK TABLE existencia, movimiento IN SHARE ROW EXCLUSIVE MODE;
    IF cardinality(errores_apertura(acta.partidas,acta.total_acta))>0 THEN
        RAISE EXCEPTION 'El inventario o los catálogos cambiaron desde la revisión';
    END IF;
    UPDATE acta_apertura SET confirmado_por=p_usuario, confirmado_en=now()
        WHERE id=p_id RETURNING * INTO acta;
    FOR fila IN
        SELECT a.id articulo_id,u.id ubicacion_id,l.id lote_id,p.cantidad
        FROM jsonb_to_recordset(acta.partidas) AS p(articulo text, ubicacion text, lote text, cantidad numeric)
        JOIN articulo a ON a.clave=p.articulo JOIN ubicacion u ON u.clave=p.ubicacion
        LEFT JOIN lote l ON l.articulo_id=a.id AND l.lote=p.lote
        ORDER BY a.id,u.id,l.id
    LOOP
        INSERT INTO existencia(articulo_id,ubicacion_id,lote_id,cantidad)
            VALUES(fila.articulo_id,fila.ubicacion_id,fila.lote_id,fila.cantidad)
            RETURNING cantidad INTO saldo;
        IF saldo>0 THEN
            INSERT INTO movimiento(tipo,articulo_id,ubicacion_id,lote_id,cantidad,saldo_resultante,
                                   referencia_tipo,referencia_id,usuario_id,ocurrido_en)
            VALUES('ENTRADA',fila.articulo_id,fila.ubicacion_id,fila.lote_id,saldo,saldo,
                   'SALDO_INICIAL',p_id,p_usuario,acta.corte);
        END IF;
    END LOOP;
    RETURN acta;
END $$;

GRANT SELECT ON almacen.movimiento, almacen.acta_apertura TO almacen_lector;
GRANT SELECT ON almacen.recepcion, almacen.salida, almacen.conteo_fisico, almacen.merma,
    almacen.devolucion_area, almacen.transferencia TO almacen_lector;
REVOKE ALL ON FUNCTION almacen.revisar_apertura(uuid,text,timestamptz,numeric,jsonb,uuid),
    almacen.confirmar_apertura(uuid,uuid) FROM PUBLIC;
DO $$ BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
        GRANT SELECT, INSERT, UPDATE ON almacen.acta_apertura TO almacen_escritor;
        GRANT EXECUTE ON FUNCTION almacen.revisar_apertura(uuid,text,timestamptz,numeric,jsonb,uuid),
            almacen.confirmar_apertura(uuid,uuid) TO almacen_escritor;
    END IF;
END $$;
COMMIT;
