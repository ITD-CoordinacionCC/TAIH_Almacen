BEGIN;

-- These are application operations, separate from the automatic audit triggers.
CREATE FUNCTION almacen.registrar_bitacora_operativa(
    p_usuario uuid, p_accion text, p_entidad text, p_entidad_id uuid, p_detalle jsonb
) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_usuario IS NULL OR p_usuario = '00000000-0000-0000-0000-000000000000'::uuid
       OR p_entidad_id IS NULL OR p_entidad_id = '00000000-0000-0000-0000-000000000000'::uuid
       OR jsonb_typeof(p_detalle) IS DISTINCT FROM 'object'
       OR NOT EXISTS (
           SELECT 1 FROM (VALUES
               ('ACUSE_SALIDA', 'salida'),
               ('DESPACHO_CONFIRMADO', 'salida'),
               ('RESERVA_CANCELADA', 'requisicion_interna'),
               ('RESERVA_REPROGRAMADA', 'requisicion_interna'),
               ('EXCEPCION_APROBADA', 'ROTACION'),
               ('TRANSFERENCIA_AUTORIZADA', 'transferencia'),
               ('TRANSFERENCIA_RECIBIDA', 'transferencia'),
               ('DEVOLUCION_INTERNA', 'devolucion_area'),
               ('MERMA_REPORTADA', 'merma'),
               ('MERMA_BAJA_AUTORIZADA', 'merma'),
               ('MERMA_DISPOSICION_REGISTRADA', 'merma'),
               ('REPARTO_PRIORIZADO', 'articulo'),
               ('RETIRO_LOTE_INICIADO', 'lote'),
               ('RETIRO_DESTINO_CONFIRMADO', 'lote'),
               ('RETIRO_LOTE_CERRADO', 'lote')
           ) AS permitida(accion, entidad)
           WHERE permitida.accion = p_accion AND permitida.entidad = p_entidad
       )
    THEN
        RAISE EXCEPTION 'Evento de bitacora operativa no permitido' USING ERRCODE = '22023';
    END IF;

    INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
    VALUES (p_usuario, p_accion, p_entidad, p_entidad_id, p_detalle);
END;
$$;

REVOKE ALL ON FUNCTION almacen.registrar_bitacora_operativa(uuid,text,text,uuid,jsonb) FROM PUBLIC;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON almacen.bitacora FROM almacen_escritor;
GRANT EXECUTE ON FUNCTION almacen.registrar_bitacora_operativa(uuid,text,text,uuid,jsonb)
TO almacen_escritor;

COMMIT;