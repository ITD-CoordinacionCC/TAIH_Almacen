-- Datos sinteticos para una base temporal CU-43. No ejecutar sobre datos reales.
DO $$
DECLARE zona uuid; area_ts uuid:=md5('cu43:ts')::uuid; area_ph uuid:=md5('cu43:ph')::uuid;
 articulo uuid:=md5('cu43:articulo-equipo')::uuid; solicitud uuid:=md5('cu43:solicitud')::uuid;
 actor uuid:=md5('cu43:responsable')::uuid; etiqueta text; pieza uuid; resultado jsonb;
BEGIN
 SELECT id INTO STRICT zona FROM almacen.ubicacion WHERE clave='REST-ZONA';
 INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES
  (area_ts,'REST-TS','Trabajo Social ficticio','TS'),(area_ph,'REST-PH','Piso ficticio','HOS');
 INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
 SELECT articulo,'REST-EQUIPO','Equipo ficticio CU43',id,'PZA','EQUIPO' FROM almacen.categoria WHERE clave='EQUIPO';
 INSERT INTO almacen.solicitud_equipo(id,folio,area_id,folio_referencia,paciente_uuid,solicitado_por,fecha_requerida,datos_originales,estado,motivo)
 VALUES(solicitud,'EQ-REST-001',area_ts,'TS-REST-001',md5('cu43:paciente-ficticio')::uuid,
  md5('cu43:solicitante')::uuid,now()+interval '2 days',jsonb_build_object(
   'folioReferencia','TS-REST-001','pacienteUuid',md5('cu43:paciente-ficticio')::uuid,'fechaRequerida',now()+interval '2 days',
   'indicacionClinica',jsonb_build_object('personalUuid',actor,'referencia','PRUEBA-SIN-PACIENTE-REAL'),
   'receptorPrevisto',jsonb_build_object('nombre','Familiar ficticio','relacion','HIJA'),
   'partidas',jsonb_build_array(jsonb_build_object('claveEquipo','REST-EQUIPO','cantidad',5))),
   'AUTORIZADO','Autorizacion ficticia de ensayo');
 INSERT INTO almacen.solicitud_equipo_partida VALUES(solicitud,articulo,5,5);
 FOREACH etiqueta IN ARRAY ARRAY['RESERVADO','ASIGNADO','RETORNO','MANTENIMIENTO','APTO'] LOOP
  pieza:=md5('cu43:pieza:'||etiqueta)::uuid;
  INSERT INTO almacen.equipo_hospitalario(id,articulo_id,numero_inventario,ubicacion_id,area_id,estado_custodia,bloqueado_revision,version)
  VALUES(pieza,articulo,'INV-REST-'||etiqueta,
   CASE WHEN etiqueta='ASIGNADO' THEN NULL ELSE zona END,
   CASE WHEN etiqueta='ASIGNADO' THEN area_ts ELSE NULL END,
   CASE WHEN etiqueta IN ('RESERVADO','ASIGNADO') THEN etiqueta ELSE 'ALMACEN' END,
   etiqueta NOT IN ('RESERVADO','ASIGNADO'),4);
  IF etiqueta='RESERVADO' THEN
   INSERT INTO almacen.reserva_equipo_domiciliario VALUES(pieza,solicitud);
  ELSE
   INSERT INTO almacen.asignacion_equipo(id,equipo_id,area_id,entregado_por,entregado_en,
    solicitud_equipo_id,receptor_domiciliario,fecha_prevista_devolucion,
    devuelto_en,recibido_devolucion_por,condicion_devolucion,observacion)
   VALUES(md5('cu43:asignacion:'||etiqueta)::uuid,pieza,area_ts,actor,now()-interval '3 days',solicitud,
    jsonb_build_object('nombre','Familiar ficticio','relacion','HIJA'),now()+interval '5 days',
    CASE WHEN etiqueta='ASIGNADO' THEN NULL ELSE now()-interval '1 day' END,
    CASE WHEN etiqueta='ASIGNADO' THEN NULL ELSE actor END,
    CASE WHEN etiqueta='ASIGNADO' THEN NULL ELSE 'BUENA' END,'Ensayo sintetico de recuperacion');
  END IF;
  IF etiqueta IN ('MANTENIMIENTO','APTO') THEN
   PERFORM almacen.revisar_equipo_devuelto(md5('cu43:revision:'||etiqueta)::uuid,pieza,4,
    CASE WHEN etiqueta='APTO' THEN 'APTO' ELSE 'REQUIERE_MANTENIMIENTO' END,
    'Dictamen ficticio de recuperacion '||etiqueta,actor);
  END IF;
 END LOOP;
 resultado:=jsonb_build_object('solicitudId',solicitud,'folioSolicitud','EQ-REST-001','folioReferencia','TS-REST-001',
  'pacienteUuid',md5('cu43:paciente-ficticio')::uuid,'estado','DEVUELTO_PARCIAL','motivo','Autorizacion ficticia de ensayo',
  'fechaRequerida',(SELECT fecha_requerida FROM almacen.solicitud_equipo WHERE id=solicitud),
  'partidas',jsonb_build_array(jsonb_build_object('claveEquipo','REST-EQUIPO','solicitada',5,'autorizada',5,'entregada',4,'pendiente',1,'devuelta',3)),
  'equipos',(SELECT jsonb_agg(jsonb_build_object('equipoId',e.id,'numeroInventario',e.numero_inventario,'claveEquipo','REST-EQUIPO',
    'entregadoEn',a.entregado_en,'fechaPrevistaDevolucion',a.fecha_prevista_devolucion,'devueltoEn',a.devuelto_en,
    'condicionDevolucion',a.condicion_devolucion,'receptorReal',a.receptor_domiciliario) ORDER BY e.id)
   FROM almacen.asignacion_equipo a JOIN almacen.equipo_hospitalario e ON e.id=a.equipo_id WHERE a.solicitud_equipo_id=solicitud),
  'reservas',jsonb_build_array(jsonb_build_object('equipoId',md5('cu43:pieza:RESERVADO')::uuid,
    'numeroInventario','INV-REST-RESERVADO','claveEquipo','REST-EQUIPO')));
 INSERT INTO almacen.operacion_prestamo_equipo(operacion_id,solicitud_id,tipo,datos,resultado)
 VALUES(md5('cu43:operacion-entrega')::uuid,solicitud,'ENTREGA',jsonb_build_object(
  'operacionId',md5('cu43:operacion-entrega')::uuid,'equipos',jsonb_build_array(md5('cu43:pieza:ASIGNADO')::uuid),
  'receptorReal',jsonb_build_object('nombre','Familiar ficticio','relacion','HIJA'),'fechaPrevistaDevolucion',now()+interval '5 days'),resultado);
 PERFORM almacen.auditar_prestamo_equipo(actor,solicitud,'ENTREGA');
 INSERT INTO almacen.reporte_mantenimiento(folio,area_id,folio_referencia,datos,estado,equipo_disponible,resolucion,cerrado_en,cerrado_por)
 SELECT 'MANT-REST-'||n,area_ph,'PH-REST-'||n,jsonb_build_object(
   'FolioReferencia','PH-REST-'||n,'Habitacion','HAB-FICTICIA','Cama','CAMA-FICTICIA','Equipo','Equipo de prueba',
   'NumeroInventario','INV-REST-MANTENIMIENTO','Descripcion','Falla sintetica CU43','Prioridad','NORMAL','ReportadoPorUuid',actor),
  CASE WHEN n=1 THEN 'ABIERTO' ELSE 'CERRADO' END,CASE WHEN n=1 THEN NULL ELSE false END,
  CASE WHEN n=1 THEN NULL ELSE 'Resolucion ficticia' END,CASE WHEN n=1 THEN NULL ELSE now() END,
  CASE WHEN n=1 THEN NULL ELSE actor END FROM generate_series(1,2) n;
END $$;
