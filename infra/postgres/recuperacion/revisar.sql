\getenv autoriza CU43_AUTORIZA
\getenv acta CU43_ACTA
BEGIN ISOLATION LEVEL REPEATABLE READ;
WITH series AS (
    SELECT DISTINCT ON (articulo_id,ubicacion_id,lote_id) articulo_id,ubicacion_id,lote_id,saldo_resultante
    FROM almacen.movimiento ORDER BY articulo_id,ubicacion_id,lote_id,id DESC
), diferencias AS (
    SELECT e.articulo_id,e.ubicacion_id,e.lote_id,e.cantidad,s.saldo_resultante
    FROM almacen.v_existencia_disponible e LEFT JOIN series s ON s.articulo_id=e.articulo_id AND s.ubicacion_id=e.ubicacion_id
        AND s.lote_id IS NOT DISTINCT FROM e.lote_id
    WHERE e.cantidad<>coalesce(s.saldo_resultante,0) OR e.cantidad<e.reservada+e.cuarentena
    UNION ALL SELECT s.articulo_id,s.ubicacion_id,s.lote_id,NULL,s.saldo_resultante FROM series s
    WHERE s.saldo_resultante<>0 AND NOT EXISTS(SELECT FROM almacen.existencia e WHERE e.articulo_id=s.articulo_id
        AND e.ubicacion_id=s.ubicacion_id AND e.lote_id IS NOT DISTINCT FROM s.lote_id)
), referencias AS (
    SELECT m.id,m.referencia_tipo,m.referencia_id FROM almacen.movimiento m WHERE NOT CASE m.referencia_tipo
        WHEN 'RECEPCION' THEN EXISTS(SELECT FROM almacen.recepcion WHERE id=m.referencia_id)
        WHEN 'SALIDA' THEN EXISTS(SELECT FROM almacen.salida WHERE id=m.referencia_id)
        WHEN 'CONTEO' THEN EXISTS(SELECT FROM almacen.conteo_fisico WHERE id=m.referencia_id)
        WHEN 'MERMA' THEN EXISTS(SELECT FROM almacen.merma WHERE id=m.referencia_id)
        WHEN 'DEVOLUCION' THEN EXISTS(SELECT FROM almacen.devolucion_area WHERE id=m.referencia_id)
        WHEN 'SALDO_INICIAL' THEN EXISTS(SELECT FROM almacen.acta_apertura WHERE id=m.referencia_id)
        WHEN 'TRANSFERENCIA' THEN EXISTS(SELECT FROM almacen.transferencia WHERE id=m.referencia_id)
        ELSE false END
    UNION ALL
    SELECT NULL::bigint,'CONTINGENCIA/'||c.folio,c.referencia_id FROM almacen.registro_contingencia c
    WHERE c.regularizado_en IS NOT NULL AND NOT CASE c.tipo
        WHEN 'RECEPCION' THEN EXISTS(SELECT FROM almacen.recepcion WHERE id=c.referencia_id AND folio=c.folio_digital)
        WHEN 'SALIDA' THEN EXISTS(SELECT FROM almacen.salida WHERE id=c.referencia_id AND folio=c.folio_digital)
        ELSE false END
), faltantes AS (
    SELECT c.* FROM recuperacion.control c WHERE NOT CASE c.tipo
        WHEN 'RECEPCION' THEN EXISTS(SELECT FROM almacen.recepcion r JOIN almacen.movimiento m ON
            m.referencia_tipo='RECEPCION' AND m.referencia_id=r.id WHERE r.folio=c.folio)
        WHEN 'SALIDA' THEN EXISTS(SELECT FROM almacen.salida s JOIN almacen.movimiento m ON
            m.referencia_tipo='SALIDA' AND m.referencia_id=s.id WHERE s.folio=c.folio)
        WHEN 'CONTINGENCIA' THEN EXISTS(SELECT FROM almacen.registro_contingencia WHERE folio=c.folio AND regularizado_en IS NOT NULL)
        WHEN 'APERTURA' THEN EXISTS(SELECT FROM almacen.acta_apertura WHERE folio=c.folio AND confirmado_en IS NOT NULL)
        WHEN 'REABASTO' THEN EXISTS(SELECT FROM almacen.requisicion_compra WHERE folio=c.folio)
        ELSE false END
), medidas AS (
    SELECT e.*,extract(epoch FROM (inicio-corte)) ventana_rpo,
        extract(epoch FROM (clock_timestamp()-inicio)) transcurrido_rto,
        coalesce((SELECT jsonb_agg(to_jsonb(d)) FROM diferencias d),'[]') saldos_discrepantes,
        coalesce((SELECT jsonb_agg(to_jsonb(r)) FROM referencias r),'[]') referencias_invalidas,
        coalesce((SELECT jsonb_agg(to_jsonb(f)) FROM faltantes f),'[]') folios_pendientes
    FROM recuperacion.expediente e
), resultado AS (
    SELECT to_jsonb(m)-'unico' || jsonb_build_object('base',current_database(),'estado',
        CASE WHEN ventana_rpo>objetivo_rpo OR transcurrido_rto>objetivo_rto OR saldos_discrepantes<>'[]'
            OR referencias_invalidas<>'[]' OR folios_pendientes<>'[]' THEN 'ESCALADA'
        WHEN :'autoriza'='-' THEN 'PENDIENTE_AUTORIZACION' ELSE 'REAPERTURA_AUTORIZADA' END,
        'responsableRevision',nullif(:'autoriza','-'),'acta',nullif(:'acta','-')) AS informe FROM medidas m
)
INSERT INTO recuperacion.revision(informe) SELECT informe FROM resultado RETURNING informe;
COMMIT;
