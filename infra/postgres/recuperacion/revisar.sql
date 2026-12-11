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
), equipos_inconsistentes AS (
    SELECT e.id,'CUSTODIA_ASIGNACION_RESERVA' motivo
    FROM almacen.equipo_hospitalario e
    LEFT JOIN almacen.asignacion_equipo a ON a.equipo_id=e.id AND a.devuelto_en IS NULL
    LEFT JOIN almacen.reserva_equipo_domiciliario r ON r.equipo_id=e.id
    WHERE (e.estado_custodia='ASIGNADO') IS DISTINCT FROM (a.id IS NOT NULL)
       OR (e.estado_custodia='RESERVADO') IS DISTINCT FROM (r.equipo_id IS NOT NULL)
       OR (a.id IS NOT NULL AND (e.area_id IS DISTINCT FROM a.area_id OR e.ubicacion_id IS NOT NULL))
       OR (r.equipo_id IS NOT NULL AND (a.id IS NOT NULL OR e.bloqueado_revision OR e.estado_operativo<>'DISPONIBLE'))
    UNION ALL
    SELECT e.id,'RETORNO_SIN_DICTAMEN_APTO'
    FROM almacen.equipo_hospitalario e
    JOIN LATERAL (SELECT id,solicitud_equipo_id FROM almacen.asignacion_equipo
        WHERE equipo_id=e.id AND devuelto_en IS NOT NULL ORDER BY devuelto_en DESC,id DESC LIMIT 1) a ON true
    WHERE a.solicitud_equipo_id IS NOT NULL AND e.estado_custodia='ALMACEN' AND NOT e.bloqueado_revision
      AND NOT EXISTS(SELECT FROM almacen.revision_equipo_devuelto d
        WHERE d.asignacion_id=a.id AND d.equipo_id=e.id AND d.decision='APTO'
          AND (d.resultado->>'version')::integer<=e.version)
    UNION ALL
    SELECT e.id,'RESERVA_SIN_AUTORIZACION'
    FROM almacen.reserva_equipo_domiciliario r JOIN almacen.equipo_hospitalario e ON e.id=r.equipo_id
    JOIN almacen.solicitud_equipo s ON s.id=r.solicitud_id
    LEFT JOIN almacen.solicitud_equipo_partida p ON p.solicitud_id=s.id AND p.articulo_id=e.articulo_id
    WHERE s.estado<>'AUTORIZADO' OR coalesce(p.autorizada,0)=0
    UNION ALL
    SELECT p.solicitud_id,'PIEZAS_SUPERAN_AUTORIZACION'
    FROM almacen.solicitud_equipo_partida p
    WHERE p.autorizada < (SELECT count(*) FROM almacen.asignacion_equipo a
        JOIN almacen.equipo_hospitalario e ON e.id=a.equipo_id
        WHERE a.solicitud_equipo_id=p.solicitud_id AND e.articulo_id=p.articulo_id)
      + (SELECT count(*) FROM almacen.reserva_equipo_domiciliario r
        JOIN almacen.equipo_hospitalario e ON e.id=r.equipo_id
        WHERE r.solicitud_id=p.solicitud_id AND e.articulo_id=p.articulo_id)
    UNION ALL
    SELECT d.equipo_id,'DICTAMEN_INCONSISTENTE'
    FROM almacen.revision_equipo_devuelto d JOIN almacen.asignacion_equipo a ON a.id=d.asignacion_id
    WHERE a.equipo_id<>d.equipo_id OR a.devuelto_en IS NULL OR d.version_origen<1
       OR nullif(btrim(d.motivo),'') IS NULL
       OR d.resultado->>'equipoId' IS DISTINCT FROM d.equipo_id::text
       OR d.resultado->>'operacionId' IS DISTINCT FROM d.operacion_id::text
       OR d.resultado->>'decision' IS DISTINCT FROM d.decision
       OR (d.resultado->>'version')::integer IS DISTINCT FROM d.version_origen+1
       OR (d.resultado->>'bloqueadoRevision')::boolean IS DISTINCT FROM (d.decision<>'APTO')
       OR NOT EXISTS(SELECT FROM almacen.bitacora b WHERE b.entidad_id=d.equipo_id
          AND b.accion='REVISION_EQUIPO_DEVUELTO' AND b.usuario_id=d.registrado_por
          AND b.detalle->>'operacionId'=d.operacion_id::text)
), faltantes AS (
    SELECT c.* FROM recuperacion.control c WHERE NOT CASE c.tipo
        WHEN 'RECEPCION' THEN EXISTS(SELECT FROM almacen.recepcion r JOIN almacen.movimiento m ON
            m.referencia_tipo='RECEPCION' AND m.referencia_id=r.id WHERE r.folio=c.folio)
        WHEN 'SALIDA' THEN EXISTS(SELECT FROM almacen.salida s JOIN almacen.movimiento m ON
            m.referencia_tipo='SALIDA' AND m.referencia_id=s.id WHERE s.folio=c.folio)
        WHEN 'CONTINGENCIA' THEN EXISTS(SELECT FROM almacen.registro_contingencia WHERE folio=c.folio AND regularizado_en IS NOT NULL)
        WHEN 'APERTURA' THEN EXISTS(SELECT FROM almacen.acta_apertura WHERE folio=c.folio AND confirmado_en IS NOT NULL)
        WHEN 'REABASTO' THEN EXISTS(SELECT FROM almacen.requisicion_compra WHERE folio=c.folio)
        WHEN 'MANTENIMIENTO' THEN EXISTS(SELECT FROM almacen.reporte_mantenimiento WHERE folio=c.folio)
        WHEN 'PRESTAMO_EQUIPO' THEN EXISTS(SELECT FROM almacen.solicitud_equipo WHERE folio=c.folio)
        WHEN 'REVISION_EQUIPO' THEN EXISTS(SELECT FROM almacen.revision_equipo_devuelto WHERE operacion_id::text=c.folio)
        ELSE false END
), medidas AS (
    SELECT e.*,extract(epoch FROM (inicio-corte)) ventana_rpo,
        extract(epoch FROM (clock_timestamp()-inicio)) transcurrido_rto,
        coalesce((SELECT jsonb_agg(to_jsonb(d)) FROM diferencias d),'[]') saldos_discrepantes,
        coalesce((SELECT jsonb_agg(to_jsonb(r)) FROM referencias r),'[]') referencias_invalidas,
        coalesce((SELECT jsonb_agg(to_jsonb(f)) FROM faltantes f),'[]') folios_pendientes,
        coalesce((SELECT jsonb_agg(to_jsonb(q)) FROM equipos_inconsistentes q),'[]') equipos_inconsistentes
    FROM recuperacion.expediente e
), resultado AS (
    SELECT to_jsonb(m)-'unico' || jsonb_build_object('base',current_database(),'estado',
        CASE WHEN ventana_rpo>objetivo_rpo OR transcurrido_rto>objetivo_rto OR saldos_discrepantes<>'[]'
            OR referencias_invalidas<>'[]' OR folios_pendientes<>'[]' OR equipos_inconsistentes<>'[]' THEN 'ESCALADA'
        WHEN :'autoriza'='-' THEN 'PENDIENTE_AUTORIZACION' ELSE 'REAPERTURA_AUTORIZADA' END,
        'responsableRevision',nullif(:'autoriza','-'),'acta',nullif(:'acta','-')) AS informe FROM medidas m
)
INSERT INTO recuperacion.revision(informe) SELECT informe FROM resultado RETURNING informe;
COMMIT;
