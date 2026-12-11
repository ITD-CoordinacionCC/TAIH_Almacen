DO $$ BEGIN
 IF (SELECT count(*) FROM almacen.equipo_hospitalario)<>5
 OR (SELECT count(*) FROM almacen.asignacion_equipo)<>4
 OR (SELECT count(*) FROM almacen.reserva_equipo_domiciliario)<>1
 OR (SELECT count(*) FROM almacen.revision_equipo_devuelto)<>2
 OR (SELECT count(*) FROM almacen.reporte_mantenimiento)<>2
 OR (SELECT count(*) FROM almacen.operacion_prestamo_equipo)<>1
 OR (SELECT count(*) FROM almacen.v_equipo_disponible)<>1 THEN
  RAISE EXCEPTION 'Estados sinteticos no restaurados por completo';
 END IF;
END $$;
SET ROLE almacen_escritor;
DO $$ DECLARE r jsonb; BEGIN
 r:=almacen.revisar_equipo_devuelto(md5('cu43:revision:APTO')::uuid,md5('cu43:pieza:APTO')::uuid,4,
  'APTO','Dictamen ficticio de recuperacion APTO',md5('cu43:responsable')::uuid);
 IF (r->>'version')::integer<>5 OR (r->>'bloqueadoRevision')::boolean THEN
  RAISE EXCEPTION 'Reintento no devolvio el dictamen original';
 END IF;
 BEGIN
  UPDATE almacen.revision_equipo_devuelto SET motivo='Alteracion no autorizada';
  RAISE EXCEPTION 'El escritor puede editar el dictamen';
 EXCEPTION WHEN insufficient_privilege THEN NULL;
 END;
 BEGIN
  UPDATE almacen.bitacora SET accion='Alteracion no autorizada';
  RAISE EXCEPTION 'El escritor puede editar la bitacora';
 EXCEPTION WHEN insufficient_privilege THEN NULL;
 END;
END $$;
RESET ROLE;
-- Demuestra que se puede continuar el flujo con el escritor, sin cambiar la evidencia restaurada.
BEGIN;
SET LOCAL ROLE almacen_escritor;
SELECT almacen.revisar_equipo_devuelto(md5('cu43:revision:POST_RESTORE')::uuid,md5('cu43:pieza:RETORNO')::uuid,4,
 'APTO','Ensayo transaccional posterior a restauracion',md5('cu43:responsable')::uuid);
ROLLBACK;
