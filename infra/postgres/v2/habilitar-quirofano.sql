-- psql -v area_id=... -v modulo=... -f habilitar-quirofano.sql
BEGIN;
LOCK TABLE almacen.area_ref IN SHARE ROW EXCLUSIVE MODE;
CREATE TEMP TABLE area_qx_config ON COMMIT DROP AS
SELECT :'area_id'::uuid AS area_id, :'modulo'::text AS modulo;
DO $$
DECLARE q area_qx_config%ROWTYPE;
BEGIN
    SELECT * INTO STRICT q FROM area_qx_config;
    IF q.area_id = '00000000-0000-0000-0000-000000000000' OR trim(q.modulo) = ''
       OR EXISTS (SELECT FROM almacen.area_ref a
                  WHERE (a.area_id = q.area_id AND (a.modulo <> q.modulo OR NOT a.activo))
                     OR (a.clave = 'QUIROFANO' AND a.area_id <> q.area_id)) THEN
        RAISE EXCEPTION 'Verifique el area y el modulo de Quirofano';
    END IF;
    INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo)
    VALUES(q.area_id,'QUIROFANO','Quirofano',q.modulo) ON CONFLICT(area_id) DO NOTHING;
END $$;
COMMIT;
