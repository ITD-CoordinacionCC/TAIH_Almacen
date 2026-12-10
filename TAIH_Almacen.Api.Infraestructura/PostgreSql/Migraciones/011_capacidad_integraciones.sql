\connect hsp_almacen
BEGIN;
ALTER TABLE almacen.ubicacion ADD COLUMN para_contingencia boolean NOT NULL DEFAULT false;

CREATE FUNCTION almacen.estimar_capacidad(p_tipo uuid,p_desde date,p_hasta date)
RETURNS jsonb LANGUAGE plpgsql STABLE SET search_path=pg_catalog,almacen,pg_temp AS $$
DECLARE ficha ficha_consumo%ROWTYPE; cabecera jsonb; calculo jsonb; motivo text;
BEGIN
    IF p_desde IS NULL OR p_hasta IS NULL OR p_desde<current_date OR p_desde>p_hasta THEN
        RAISE EXCEPTION 'El horizonte debe iniciar hoy o después y terminar en la fecha inicial o posterior' USING ERRCODE='22023';
    END IF;
    SELECT jsonb_build_object('tipoAtencionId',t.id,'servicioId',t.area_id,'corte',statement_timestamp(),
        'desde',p_desde,'hasta',p_hasta) INTO STRICT cabecera FROM tipo_atencion t WHERE t.id=p_tipo;
    SELECT * INTO ficha FROM ficha_consumo WHERE tipo_atencion_id=p_tipo AND aprobada_en IS NOT NULL
        AND vigente_desde<=p_desde ORDER BY vigente_desde DESC LIMIT 1;
    IF NOT FOUND THEN motivo:='SIN_FICHA_APROBADA';
    ELSIF EXISTS(SELECT FROM ficha_consumo WHERE tipo_atencion_id=p_tipo AND aprobada_en IS NOT NULL
        AND vigente_desde>p_desde AND vigente_desde<=p_hasta) THEN motivo:='CAMBIO_DE_VERSION_EN_HORIZONTE';
    END IF;
    cabecera:=cabecera||jsonb_build_object('fichaId',ficha.id,'unidadAtencion',ficha.unidad_atencion);
    IF motivo IS NOT NULL THEN RETURN cabecera||jsonb_build_object('motivo',motivo,'capacidad',NULL,'capacidadContingencia',NULL); END IF;

    WITH insumos AS (
        SELECT i.*,a.clave,a.unidad_medida FROM ficha_consumo_insumo i JOIN articulo a ON a.id=i.articulo_id WHERE ficha_id=ficha.id
    ), saldos AS (
        SELECT v.articulo_id,sum(v.disponible) FILTER(WHERE NOT u.para_contingencia) normal,
            sum(v.disponible) FILTER(WHERE u.para_contingencia) contingencia
        FROM v_existencia_disponible v JOIN insumos i ON i.articulo_id=v.articulo_id
        JOIN ubicacion u ON u.id=v.ubicacion_id AND u.activo LEFT JOIN lote l ON l.id=v.lote_id
        WHERE l.caducidad IS NULL OR l.caducidad>p_hasta GROUP BY v.articulo_id
    ), compromisos AS (
        SELECT d.articulo_id,sum(greatest(d.cantidad_autorizada-d.cantidad_surtida-coalesce(r.activa,0),0)) pendiente,
            bool_or(d.cantidad_autorizada IS NULL) sin_cantidad
        FROM requisicion_detalle d JOIN insumos i ON i.articulo_id=d.articulo_id
        JOIN requisicion_interna q ON q.id=d.requisicion_id AND q.estado IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL')
        LEFT JOIN LATERAL (SELECT sum(cantidad) activa FROM reserva_inventario
            WHERE requisicion_detalle_id=d.id AND estado='ACTIVA') r ON true GROUP BY d.articulo_id
    ), detalle AS (
        SELECT i.articulo_id,i.clave,i.unidad_base,i.cantidad AS consumo,
            greatest(coalesce(s.normal,0)-coalesce(c.pendiente,0),0) AS ordinario,
            coalesce(s.contingencia,0) AS contingencia,coalesce(c.pendiente,0) AS compromiso_sin_reserva,
            coalesce(c.sin_cantidad,false) OR i.unidad_base<>i.unidad_medida OR i.cantidad IS NULL AS incompleto
        FROM insumos i LEFT JOIN saldos s USING(articulo_id) LEFT JOIN compromisos c USING(articulo_id)
    ), capacidades AS (
        SELECT d.*,floor(ordinario/consumo) atenciones,floor(contingencia/consumo) atenciones_contingencia FROM detalle d
    ), resumen AS (
        SELECT min(atenciones) capacidad,min(atenciones_contingencia) reserva,bool_or(incompleto) incompleto,
            jsonb_agg(to_jsonb(c) ORDER BY clave) insumos FROM capacidades c
    )
    SELECT jsonb_build_object('capacidad',CASE WHEN NOT incompleto THEN capacidad END,
        'capacidadContingencia',CASE WHEN NOT incompleto THEN reserva END,'insumos',insumos,
        'limitantes',CASE WHEN NOT incompleto THEN (SELECT jsonb_agg(clave ORDER BY clave) FROM capacidades WHERE atenciones=capacidad) END,
        'motivo',CASE WHEN incompleto OR insumos IS NULL THEN 'DATOS_INCOMPLETOS' END)
    INTO calculo FROM resumen;
    RETURN cabecera||calculo;
END $$;
-- Consulta de solo lectura con acceso limitado al resultado agregado.
ALTER FUNCTION almacen.estimar_capacidad(uuid,date,date) SECURITY DEFINER;
REVOKE ALL ON FUNCTION almacen.estimar_capacidad(uuid,date,date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION almacen.estimar_capacidad(uuid,date,date) TO almacen_lector;

CREATE OR REPLACE VIEW almacen.v_capacidad_atencion AS
WITH vigentes AS (
    SELECT DISTINCT tipo_atencion_id FROM almacen.ficha_consumo
    WHERE aprobada_en IS NOT NULL AND vigente_desde<=current_date
)
SELECT v.tipo_atencion_id,(almacen.estimar_capacidad(v.tipo_atencion_id,current_date,current_date)->>'capacidad')::numeric AS capacidad_teorica
FROM vigentes v
UNION ALL
SELECT c.tipo_atencion_id,min(floor(coalesce(s.total,0)/c.cantidad_por_atencion)) FROM almacen.consumo_previsto c
LEFT JOIN (SELECT e.articulo_id,sum(e.disponible) AS total FROM almacen.v_existencia_disponible e
    JOIN almacen.ubicacion u ON u.id=e.ubicacion_id WHERE u.activo AND NOT u.para_contingencia GROUP BY e.articulo_id) s
    ON s.articulo_id=c.articulo_id
WHERE NOT EXISTS(SELECT FROM vigentes v WHERE v.tipo_atencion_id=c.tipo_atencion_id) GROUP BY c.tipo_atencion_id;

ALTER TABLE almacen.outbox_evento ADD COLUMN escalado_en timestamptz;
CREATE TABLE almacen.intento_integracion (
    evento_id uuid NOT NULL REFERENCES almacen.outbox_evento(id) ON DELETE CASCADE,
    numero integer NOT NULL, solicitado_por uuid, fecha timestamptz NOT NULL DEFAULT clock_timestamp(),
    resultado text NOT NULL, diagnostico text, acuse text, PRIMARY KEY(evento_id,numero)
);
CREATE VIEW almacen.supervision_integracion AS
SELECT o.id,o.agregado_tipo,o.agregado_id,coalesce(o.payload->>'folio',o.payload->>'clave_evento',o.agregado_id::text) folio,
    o.tipo_evento,o.correlation_id,o.ocurrido_en,o.publicado_en,o.intentos,o.ultimo_error,o.siguiente_intento,o.escalado_en,
    CASE WHEN o.publicado_en IS NOT NULL THEN 'ENTREGADO' WHEN o.escalado_en IS NOT NULL THEN 'ESCALADO'
        WHEN o.ultimo_error IS NOT NULL THEN 'ERROR' ELSE 'PENDIENTE' END estado,
    coalesce((SELECT jsonb_agg(to_jsonb(i)-'evento_id' ORDER BY i.numero) FROM almacen.intento_integracion i
        WHERE i.evento_id=o.id),'[]'::jsonb) historial
FROM almacen.outbox_evento o;
GRANT SELECT ON almacen.supervision_integracion TO almacen_lector;
DO $$ BEGIN IF EXISTS(SELECT FROM pg_roles WHERE rolname='almacen_escritor') THEN
    GRANT INSERT,SELECT ON almacen.intento_integracion TO almacen_escritor;
    GRANT EXECUTE ON FUNCTION almacen.estimar_capacidad(uuid,date,date) TO almacen_escritor;
END IF; END $$;
COMMIT;
