-- Compara todos los datos nuevos y la evidencia, sin incluir objetos del expediente de recuperacion.
SELECT encode(sha256(convert_to(jsonb_build_object(
 'solicitudes',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.solicitud_equipo t),
 'partidas',(SELECT jsonb_agg(to_jsonb(t) ORDER BY solicitud_id,articulo_id) FROM almacen.solicitud_equipo_partida t),
 'equipos',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.equipo_hospitalario t),
 'asignaciones',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.asignacion_equipo t),
 'reservas',(SELECT jsonb_agg(to_jsonb(t) ORDER BY equipo_id) FROM almacen.reserva_equipo_domiciliario t),
 'operaciones',(SELECT jsonb_agg(to_jsonb(t) ORDER BY operacion_id) FROM almacen.operacion_prestamo_equipo t),
 'dictamenes',(SELECT jsonb_agg(to_jsonb(t) ORDER BY operacion_id) FROM almacen.revision_equipo_devuelto t),
 'reportes',(SELECT jsonb_agg(to_jsonb(t) ORDER BY folio) FROM almacen.reporte_mantenimiento t),
 'historial',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.historial_estado_equipo t),
 'bitacora',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.bitacora t),
 'eventos',(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM almacen.outbox_evento t),
 'permisos',jsonb_build_array(
   has_schema_privilege('almacen_escritor','almacen','USAGE'),
   has_schema_privilege('almacen_lector','almacen','USAGE'),
   has_function_privilege('almacen_escritor','almacen.revisar_equipo_devuelto(uuid,uuid,integer,text,text,uuid)','EXECUTE'),
   has_table_privilege('almacen_escritor','almacen.revision_equipo_devuelto','UPDATE'),
   has_table_privilege('almacen_escritor','almacen.bitacora','UPDATE'))
)::text,'UTF8')),'hex');
