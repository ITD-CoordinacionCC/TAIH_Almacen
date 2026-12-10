BEGIN;

-- El cierre administrativo no rehabilita el lote.
CREATE FUNCTION almacen.impedir_movimiento_lote_retirado()
RETURNS trigger LANGUAGE plpgsql SET search_path = almacen, public AS $$
BEGIN
    IF NEW.lote_id IS NULL THEN
        RETURN NEW;
    END IF;

    IF TG_TABLE_NAME = 'existencia' AND TG_OP = 'UPDATE' THEN
        IF NEW.lote_id IS NOT DISTINCT FROM OLD.lote_id AND NEW.cantidad <= OLD.cantidad THEN
            RETURN NEW;
        END IF;
    END IF;

    IF TG_TABLE_NAME = 'movimiento' THEN
        IF NEW.tipo NOT IN ('SALIDA','TRASPASO_SALIDA') THEN
            RETURN NEW;
        END IF;
    END IF;

    IF NOT pg_try_advisory_xact_lock_shared(hashtextextended(NEW.lote_id::text, 32)) THEN
        RAISE EXCEPTION 'El retiro del lote se esta procesando' USING ERRCODE = '55P03';
    END IF;

    IF EXISTS (
        SELECT 1 FROM bitacora WHERE entidad = 'lote' AND entidad_id = NEW.lote_id
          AND accion = 'RETIRO_LOTE_INICIADO'
    ) THEN
        RAISE EXCEPTION 'El lote esta retirado y no admite entradas a disponible ni despachos'
            USING ERRCODE = '23514';
    END IF;

    RETURN NEW;
END $$;

CREATE TRIGGER retiro_bloquea_entradas
BEFORE INSERT OR UPDATE OF cantidad, lote_id ON almacen.existencia
FOR EACH ROW EXECUTE FUNCTION almacen.impedir_movimiento_lote_retirado();

CREATE TRIGGER retiro_bloquea_despachos
BEFORE INSERT ON almacen.movimiento
FOR EACH ROW EXECUTE FUNCTION almacen.impedir_movimiento_lote_retirado();

COMMIT;