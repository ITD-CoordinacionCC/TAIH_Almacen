BEGIN;
CREATE TABLE almacen.insumo_critico_urgencias (
 articulo_id uuid PRIMARY KEY REFERENCES almacen.articulo(id),
 activo boolean NOT NULL DEFAULT true
);
CREATE TABLE almacen.aviso_urgencias (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 articulo_id uuid NOT NULL REFERENCES almacen.insumo_critico_urgencias(articulo_id),
 detectada_en timestamptz NOT NULL DEFAULT clock_timestamp(),
 acusada_en timestamptz, acusada_por uuid, cerrada_en timestamptz
);
CREATE UNIQUE INDEX aviso_urgencias_abierto ON almacen.aviso_urgencias(articulo_id) WHERE cerrada_en IS NULL;
CREATE FUNCTION almacen.evaluar_insumos_urgencias() RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
BEGIN
 PERFORM pg_advisory_xact_lock(470018);
 DROP TABLE IF EXISTS pg_temp.saldos_urgencias;
 CREATE TEMP TABLE saldos_urgencias(articulo_id uuid PRIMARY KEY,disponible numeric) ON COMMIT DROP;
 INSERT INTO pg_temp.saldos_urgencias
 SELECT c.articulo_id,CASE WHEN c.activo AND a.activo THEN
 greatest(coalesce((SELECT sum(v.disponible) FROM v_existencia_disponible v
 JOIN ubicacion u ON u.id=v.ubicacion_id AND u.activo AND u.almacen='CENTRAL' AND NOT u.para_contingencia
 WHERE v.articulo_id=c.articulo_id),0)
 -coalesce((SELECT sum(greatest(d.cantidad_autorizada-d.cantidad_surtida-coalesce(r.cantidad,0),0))
 FROM requisicion_detalle d JOIN requisicion_interna q ON q.id=d.requisicion_id
 LEFT JOIN LATERAL(SELECT sum(cantidad) cantidad FROM reserva_inventario WHERE requisicion_detalle_id=d.id AND estado='ACTIVA') r ON true
 WHERE d.articulo_id=c.articulo_id AND q.estado IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL')),0),0)
 ELSE 1 END
 FROM insumo_critico_urgencias c JOIN articulo a ON a.id=c.articulo_id;
 UPDATE aviso_urgencias a SET cerrada_en=clock_timestamp()
 FROM pg_temp.saldos_urgencias s WHERE s.articulo_id=a.articulo_id AND s.disponible>0 AND a.cerrada_en IS NULL;
 INSERT INTO aviso_urgencias(articulo_id)
 SELECT articulo_id FROM pg_temp.saldos_urgencias WHERE disponible=0
 ON CONFLICT(articulo_id) WHERE cerrada_en IS NULL DO NOTHING;
END $$;
CREATE FUNCTION almacen.acusar_aviso_urgencias(p_id uuid,p_personal uuid) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,almacen,pg_temp AS $$
BEGIN
 IF p_personal IS NULL OR p_personal='00000000-0000-0000-0000-000000000000'::uuid THEN
 RAISE EXCEPTION 'Personal requerido' USING ERRCODE='22023'; END IF;
 UPDATE aviso_urgencias SET acusada_en=coalesce(acusada_en,clock_timestamp()),
 acusada_por=coalesce(acusada_por,p_personal) WHERE id=p_id;
 IF NOT FOUND THEN RAISE EXCEPTION 'Aviso inexistente' USING ERRCODE='P0002'; END IF;
END $$;
REVOKE ALL ON FUNCTION almacen.evaluar_insumos_urgencias(),almacen.acusar_aviso_urgencias(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.evaluar_insumos_urgencias(),almacen.acusar_aviso_urgencias(uuid,uuid) TO almacen_escritor;
GRANT SELECT ON almacen.aviso_urgencias,almacen.insumo_critico_urgencias TO almacen_lector;
COMMIT;
