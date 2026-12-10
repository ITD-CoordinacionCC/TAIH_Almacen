BEGIN;
CREATE FUNCTION almacen.reubicar(p_operacion uuid,p_origen uuid,p_destino uuid,p_cantidad numeric,p_usuario uuid)
RETURNS uuid LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE fuente existencia%ROWTYPE; salida movimiento%ROWTYPE; entrada movimiento%ROWTYPE;
    saldo_origen numeric; saldo_destino numeric;
BEGIN
    IF p_cantidad IS NULL OR p_cantidad<=0 OR p_cantidad<>round(p_cantidad,2) THEN
        RAISE EXCEPTION 'Cantidad invalida';
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended(p_operacion::text,0));
    SELECT * INTO fuente FROM existencia WHERE id=p_origen;
    IF NOT FOUND THEN RAISE EXCEPTION 'Existencia origen inexistente'; END IF;
    SELECT * INTO salida FROM movimiento WHERE id_operacion=p_operacion;
    IF FOUND THEN
        SELECT * INTO entrada FROM movimiento WHERE referencia_tipo='REUBICACION' AND referencia_id=p_operacion AND tipo='TRASPASO_ENTRADA';
        IF NOT FOUND OR salida.referencia_tipo<>'REUBICACION' OR salida.tipo<>'TRASPASO_SALIDA'
            OR salida.articulo_id<>fuente.articulo_id OR salida.lote_id IS DISTINCT FROM fuente.lote_id
            OR salida.ubicacion_id<>fuente.ubicacion_id OR entrada.ubicacion_id<>p_destino
            OR salida.cantidad<>p_cantidad OR salida.usuario_id<>p_usuario THEN RAISE EXCEPTION 'Operacion reutilizada'; END IF;
        RETURN p_operacion;
    END IF;
    -- Orden estable para traslados simultaneos en sentidos opuestos.
    PERFORM id FROM ubicacion WHERE id IN (fuente.ubicacion_id,p_destino) ORDER BY id FOR UPDATE;
    IF fuente.ubicacion_id=p_destino OR NOT EXISTS(SELECT FROM ubicacion WHERE id=fuente.ubicacion_id AND almacen='CENTRAL')
       OR NOT EXISTS(SELECT FROM ubicacion u JOIN articulo a ON a.id=fuente.articulo_id
           WHERE u.id=p_destino AND u.activo AND u.almacen='CENTRAL' AND u.condicion=a.condicion_almacenamiento AND a.activo) THEN
        RAISE EXCEPTION 'Ubicaciones o articulo incompatibles';
    END IF;
    PERFORM id FROM existencia WHERE id=p_origen FOR UPDATE;
    IF NOT EXISTS(SELECT FROM v_existencia_disponible WHERE id=p_origen AND disponible>=p_cantidad) THEN
        RAISE EXCEPTION 'Saldo disponible insuficiente';
    END IF;
    UPDATE existencia SET cantidad=cantidad-p_cantidad,version=version+1,actualizado_en=now() WHERE id=p_origen RETURNING cantidad INTO saldo_origen;
    INSERT INTO existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES(fuente.articulo_id,fuente.lote_id,p_destino,p_cantidad)
      ON CONFLICT ON CONSTRAINT ux_existencia DO UPDATE SET cantidad=existencia.cantidad+excluded.cantidad,version=existencia.version+1,actualizado_en=now()
      RETURNING cantidad INTO saldo_destino;
    INSERT INTO movimiento(id_operacion,tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
    VALUES(p_operacion,'TRASPASO_SALIDA',fuente.articulo_id,fuente.lote_id,fuente.ubicacion_id,p_cantidad,saldo_origen,'REUBICACION',p_operacion,p_usuario),
          (gen_random_uuid(),'TRASPASO_ENTRADA',fuente.articulo_id,fuente.lote_id,p_destino,p_cantidad,saldo_destino,'REUBICACION',p_operacion,p_usuario);
    RETURN p_operacion;
END $$;
REVOKE ALL ON FUNCTION almacen.reubicar(uuid,uuid,uuid,numeric,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.reubicar(uuid,uuid,uuid,numeric,uuid) TO almacen_escritor;
COMMIT;
