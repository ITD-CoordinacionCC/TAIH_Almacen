BEGIN;
CREATE TABLE almacen.solicitud_cuarentena (
    id uuid PRIMARY KEY,
    existencia_id uuid NOT NULL REFERENCES almacen.existencia(id),
    cantidad numeric(12,2) NOT NULL CHECK(cantidad>0),
    motivo text NOT NULL CHECK(btrim(motivo)<>''),
    evidencia text NOT NULL CHECK(btrim(evidencia)<>''),
    responsable uuid NOT NULL,
    registrada_en timestamptz NOT NULL DEFAULT now(),
    cuarentena_id uuid UNIQUE REFERENCES almacen.cuarentena(id),
    reservas_revision uuid[] NOT NULL
);
GRANT SELECT,INSERT ON almacen.solicitud_cuarentena TO almacen_escritor;
GRANT SELECT ON almacen.solicitud_cuarentena TO almacen_lector;
CREATE FUNCTION almacen.solicitar_cuarentena(op uuid, saldo uuid, unidades numeric, razon text, soporte text, actor uuid)
RETURNS boolean LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE anterior solicitud_cuarentena%ROWTYPE; fisico numeric; retenido numeric; reservado numeric;
        reservas uuid[]; bloqueo uuid; afectada record;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended(op::text,0));
    SELECT * INTO anterior FROM solicitud_cuarentena WHERE id=op;
    IF FOUND THEN
        IF ROW(anterior.existencia_id,anterior.cantidad,anterior.motivo,anterior.evidencia,anterior.responsable)
            IS DISTINCT FROM ROW(saldo,unidades,razon,soporte,actor) THEN RAISE EXCEPTION 'Identificador reutilizado'; END IF;
        RETURN anterior.cuarentena_id IS NOT NULL;
    END IF;
    SELECT e.cantidad INTO fisico FROM existencia e JOIN ubicacion u ON u.id=e.ubicacion_id
        WHERE e.id=saldo AND u.almacen='CENTRAL' FOR UPDATE OF e;
    IF NOT FOUND THEN RAISE EXCEPTION 'Existencia fuera de CENTRAL o inexistente'; END IF;
    SELECT coalesce(sum(cantidad),0) INTO retenido FROM cuarentena WHERE existencia_id=saldo AND resuelta_en IS NULL;
    IF unidades<=0 OR unidades<>round(unidades,2) OR unidades>fisico-retenido THEN RAISE EXCEPTION 'Cantidad incompatible con el saldo fisico'; END IF;
    SELECT coalesce(sum(cantidad),0),coalesce(array_agg(id ORDER BY id),'{}') INTO reservado,reservas
      FROM reserva_inventario WHERE existencia_id=saldo AND estado='ACTIVA';
    -- Conservar las reservas mas antiguas cuando el saldo libre es insuficiente.
    reservas:='{}';
    FOR afectada IN SELECT id,cantidad FROM reserva_inventario
        WHERE existencia_id=saldo AND estado='ACTIVA' ORDER BY creado_en DESC,id LOOP
        EXIT WHEN unidades<=fisico-retenido-reservado;
        UPDATE reserva_inventario SET estado='LIBERADA' WHERE id=afectada.id AND estado='ACTIVA';
        IF FOUND THEN
            reservas:=array_append(reservas,afectada.id);
            reservado:=reservado-afectada.cantidad;
        END IF;
    END LOOP;
    INSERT INTO cuarentena(existencia_id,cantidad,motivo,registrado_por)
       VALUES(saldo,unidades,razon,actor) RETURNING id INTO bloqueo;
    INSERT INTO solicitud_cuarentena(id,existencia_id,cantidad,motivo,evidencia,responsable,cuarentena_id,reservas_revision)
      VALUES(op,saldo,unidades,razon,soporte,actor,bloqueo,reservas);
    INSERT INTO outbox_evento(agregado_tipo,agregado_id,tipo_evento,correlation_id,payload)
      SELECT 'CUARENTENA',bloqueo,'almacen.cuarentena.registrada',op,
          jsonb_build_object('existenciaId',e.id,'articuloId',e.articulo_id,'loteId',e.lote_id,
            'ubicacionId',e.ubicacion_id,'cantidad',unidades,'motivo',razon,'evidencia',soporte,
            'responsable',actor,'reservasParaReasignar',reservas,'requiereDictamenFarmacia',true,
            'requiereTrazabilidad', EXISTS(SELECT FROM movimiento m WHERE m.tipo='SALIDA'
                AND m.articulo_id=e.articulo_id AND m.lote_id IS NOT DISTINCT FROM e.lote_id
                AND m.ubicacion_id=e.ubicacion_id))
        FROM existencia e WHERE e.id=saldo;
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION almacen.solicitar_cuarentena(uuid,uuid,numeric,text,text,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.solicitar_cuarentena(uuid,uuid,numeric,text,text,uuid) TO almacen_escritor;
-- La orden pudo prepararse antes del bloqueo. Volver a validar en la primaria.
CREATE FUNCTION almacen.impedir_despacho_retenido() RETURNS trigger
LANGUAGE plpgsql SET search_path=almacen,pg_temp AS $$
DECLARE saldo uuid;
BEGIN
    IF TG_TABLE_NAME='reserva_inventario' THEN
        IF NEW.estado<>'CONSUMIDA' THEN RETURN NEW; END IF;
        IF TG_OP='UPDATE' AND OLD.estado='LIBERADA' THEN RAISE EXCEPTION 'Reserva liberada; requiere reasignacion'; END IF;
        SELECT id INTO saldo FROM existencia WHERE id=NEW.existencia_id FOR UPDATE;
    ELSE
        IF TG_TABLE_NAME='movimiento' THEN
            IF NEW.tipo NOT IN ('SALIDA','TRASPASO_SALIDA') THEN RETURN NEW; END IF;
            IF NEW.referencia_tipo='REUBICACION' AND NEW.tipo='TRASPASO_SALIDA' THEN RETURN NEW; END IF;
        END IF;
        SELECT id INTO saldo FROM existencia WHERE articulo_id=NEW.articulo_id AND ubicacion_id=NEW.ubicacion_id
          AND lote_id IS NOT DISTINCT FROM NEW.lote_id FOR UPDATE;
    END IF;
    IF EXISTS(SELECT FROM cuarentena WHERE existencia_id=saldo AND resuelta_en IS NULL) THEN
        RAISE EXCEPTION 'Despacho detenido por cuarentena abierta';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER despacho_validar_cuarentena BEFORE INSERT OR UPDATE ON almacen.salida_detalle
    FOR EACH ROW EXECUTE FUNCTION almacen.impedir_despacho_retenido();
CREATE TRIGGER movimiento_validar_cuarentena BEFORE INSERT OR UPDATE ON almacen.movimiento
    FOR EACH ROW EXECUTE FUNCTION almacen.impedir_despacho_retenido();
CREATE TRIGGER consumo_validar_cuarentena BEFORE INSERT OR UPDATE ON almacen.reserva_inventario
    FOR EACH ROW EXECUTE FUNCTION almacen.impedir_despacho_retenido();
COMMIT;
