BEGIN;

ALTER TABLE almacen.requisicion_detalle
    ADD COLUMN cantidad_cerrada numeric(12,2) NOT NULL DEFAULT 0,
    ADD COLUMN motivo_cierre_faltante text,
    ADD COLUMN faltante_cerrado_por uuid,
    ADD COLUMN faltante_cerrado_en timestamptz,
    ADD CONSTRAINT ck_cierre_faltante CHECK (
        cantidad_cerrada >= 0 AND
        cantidad_surtida + cantidad_cerrada <= COALESCE(cantidad_autorizada, 0) AND
        ((cantidad_cerrada = 0 AND motivo_cierre_faltante IS NULL AND
           faltante_cerrado_por IS NULL AND faltante_cerrado_en IS NULL)
         OR (cantidad_cerrada > 0 AND COALESCE(length(btrim(motivo_cierre_faltante)),0) BETWEEN 1 AND 500 AND
             faltante_cerrado_por IS NOT NULL AND faltante_cerrado_en IS NOT NULL))
    );

CREATE FUNCTION almacen.cerrar_faltante_solicitud(
    p_solicitud uuid, p_partida uuid, p_operador uuid, p_motivo text
) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE
    solicitud almacen.requisicion_interna%ROWTYPE;
    partida almacen.requisicion_detalle%ROWTYPE;
    faltante numeric;
BEGIN
    IF p_operador IS NULL OR COALESCE(length(btrim(p_motivo)),0) NOT BETWEEN 1 AND 500 THEN
        RAISE EXCEPTION 'Indique el responsable y el motivo de cierre';
    END IF;
    SELECT * INTO solicitud FROM almacen.requisicion_interna WHERE id=p_solicitud FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;
    SELECT * INTO partida FROM almacen.requisicion_detalle
    WHERE id=p_partida AND requisicion_id=p_solicitud FOR UPDATE;
    IF NOT FOUND THEN RETURN NULL; END IF;

    IF partida.cantidad_cerrada > 0 THEN
        IF partida.motivo_cierre_faltante IS DISTINCT FROM btrim(p_motivo) THEN
            RAISE EXCEPTION 'El faltante ya se cerro con otro motivo';
        END IF;
    ELSE
        faltante := COALESCE(partida.cantidad_autorizada,0)-partida.cantidad_surtida;
        IF solicitud.estado NOT IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL') OR faltante <= 0 THEN
            RAISE EXCEPTION 'La partida no tiene faltante autorizado que cerrar';
        END IF;

        PERFORM e.id FROM almacen.existencia e
        WHERE EXISTS (SELECT 1 FROM almacen.reserva_inventario r WHERE r.existencia_id=e.id
            AND r.requisicion_detalle_id=p_partida AND r.estado='ACTIVA')
        ORDER BY e.id FOR UPDATE OF e;

        UPDATE almacen.reserva_inventario SET estado='LIBERADA'
        WHERE requisicion_detalle_id=p_partida AND estado='ACTIVA';

        UPDATE almacen.requisicion_detalle
        SET cantidad_cerrada=faltante, motivo_cierre_faltante=btrim(p_motivo),
            faltante_cerrado_por=p_operador, faltante_cerrado_en=now()
        WHERE id=p_partida RETURNING * INTO partida;

        INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,folio,detalle)
        VALUES(p_operador,'FALTANTE_CERRADO','requisicion_interna',solicitud.id,solicitud.folio,
            jsonb_build_object('partidaId',p_partida,'cantidad',faltante,'motivo',btrim(p_motivo)));
    END IF;

    RETURN jsonb_build_object('folio',solicitud.folio,'partidaId',partida.id,
        'autorizada',partida.cantidad_autorizada,'despachada',partida.cantidad_surtida,
        'cerrada',partida.cantidad_cerrada,'pendiente',0,'motivo',partida.motivo_cierre_faltante,
        'cerradaPor',partida.faltante_cerrado_por,'cerradaEn',partida.faltante_cerrado_en);
END $$;

REVOKE ALL ON FUNCTION almacen.cerrar_faltante_solicitud(uuid,uuid,uuid,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.cerrar_faltante_solicitud(uuid,uuid,uuid,text) TO almacen_escritor;

COMMIT;