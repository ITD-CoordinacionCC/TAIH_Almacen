# Prueba local aislada. Requiere Python, .NET SDK, Docker Desktop y el Compose v2 saludable.
# Lee la configuracion de Compose en memoria; nunca imprime contrasenas.
# Crea y elimina SOLO una base nueva pendientes_recepcion_<UUID>; no toca hsp_almacen.
import pathlib,subprocess as s,uuid,json,os,time,sys
sys.stdout.reconfigure(encoding='utf-8')
os.chdir(pathlib.Path(__file__).resolve().parents[1])
configuracion=os.environ.get('ALMACEN_TEST_CONFIGURACION','VerificacionPendientes')
build=s.run(['dotnet','build','TAIH_Almacen.Api.Test/TAIH_Almacen.Api.Test.csproj','-c',configuracion,'--verbosity','quiet'])
if build.returncode:sys.exit(build.returncode)
paralelo='--paralelo' in sys.argv
for runner in pathlib.Path('TAIH_Almacen.Api.Test/bin',configuracion).rglob('TAIH_Almacen.Api.Test.dll'):
 runner.with_name('xunit.runner.json').write_text(
  json.dumps({'parallelizeTestCollections':paralelo,'maxParallelThreads':4 if paralelo else 1}),encoding='utf-8')
dc=['docker','compose','-f','compose.almacen-v2.yaml']
cfg=json.loads(s.check_output(dc+['config','--format','json']))['services']
db='pendientes_recepcion_'+uuid.uuid4().hex[:12]
def sql(n,q,service='principal',check=True):
 q='\n'.join(line for line in q.splitlines() if line.strip() != r'\connect hsp_almacen')
 if any(line.lstrip().startswith(chr(92)) for line in q.splitlines()):
  raise RuntimeError('Metacomando psql inesperado en la prueba aislada')
 r=s.run(dc+['exec','-T',service,'psql','-XqAt','-v','ON_ERROR_STOP=1','-U','almacen_admin','-d',n],input=q.encode(),stdout=s.PIPE,stderr=s.PIPE)
 if check and r.returncode:print(r.stderr.decode(errors='replace'));raise RuntimeError('Fallo SQL')
 return r
sql('postgres','CREATE DATABASE '+db)
try:
 m=pathlib.Path('TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones')
 for p in [pathlib.Path('infra/postgres/v2/esquema.sql'),*sorted(m.glob('00[3-9]_*.sql')),*sorted(m.glob('01[0-9]_*.sql')),*sorted(m.glob('02[0-6]_*.sql'))]:
  if p.name.startswith('017_'):
   sql(db,"INSERT INTO almacen.politica_caducidad(unica,zona_horaria,dias_aviso) VALUES(true,'America/Mexico_City',30);")
   previa,posterior=pathlib.Path('infra/postgres/v2/prueba_actualizacion017.sql').read_text(encoding='utf-8-sig').split('-- DESPUES_DE_017')
   sql(db,previa)
   sql(db,"""INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
      SELECT 'TRASPASO_ENTRADA',e.articulo_id,e.ubicacion_id,18,18,'TRANSFERENCIA',t.id,t.registrado_por
      FROM almacen.existencia e JOIN almacen.articulo a ON a.id=e.articulo_id CROSS JOIN almacen.transferencia t
      WHERE a.clave='TEST-UPGRADE017' AND t.folio='TEST-UPGRADE017';""")
   rechazo=sql(db,p.read_text(encoding='utf-8-sig'),check=False)
   assert rechazo.returncode!=0 and b'conciliar antes' in rechazo.stderr,'017 debe rechazar entradas historicas duplicadas'
   sql(db,"DELETE FROM almacen.movimiento WHERE referencia_tipo='TRANSFERENCIA' AND referencia_id=(SELECT id FROM almacen.transferencia WHERE folio='TEST-UPGRADE017')")
   sql(db,p.read_text(encoding='utf-8-sig'))
   sql(db,posterior)
  else:sql(db,p.read_text(encoding='utf-8-sig'))
 sql(db,"INSERT INTO almacen.politica_caducidad(unica,zona_horaria,dias_aviso) VALUES(true,'America/Mexico_City',30) ON CONFLICT(unica) DO NOTHING; GRANT USAGE ON SCHEMA almacen TO almacen_lector,almacen_escritor; GRANT SELECT ON ALL TABLES IN SCHEMA almacen TO almacen_lector; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA almacen TO almacen_escritor; GRANT USAGE,SELECT ON ALL SEQUENCES IN SCHEMA almacen TO almacen_escritor; REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON almacen.bitacora FROM almacen_escritor; REVOKE INSERT,UPDATE,DELETE ON almacen.equivalencia_insumo,almacen.propuesta_sustitucion FROM almacen_escritor; REVOKE INSERT,UPDATE,DELETE ON almacen.tramite_caducidad,almacen.reposicion_canje,almacen.plan_inventario_fisico,almacen.captura_inventario_fisico,almacen.investigacion_conteo,almacen.reconteo_fisico,almacen.cierre_inventario_fisico,almacen.partida_cierre_inventario,almacen.origen_recepcion,almacen.excepcion_entrega FROM almacen_escritor;")
 sql(db,"REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON almacen.revision_equipo_devuelto FROM almacen_escritor;")
 permisos=sql(db,"SELECT bool_or(has_table_privilege('almacen_escritor','almacen.bitacora',p)) FROM unnest(ARRAY['INSERT','UPDATE','DELETE','TRUNCATE']) AS p;")
 assert permisos.stdout.strip()==b'f','La prueba no debe conceder escritura directa sobre bitacora'
 rechazo_auditoria=sql(db,"SET ROLE almacen_escritor; SELECT almacen.registrar_bitacora_operativa(gen_random_uuid(),'EVENTO_AJENO','salida',gen_random_uuid(),'{}');",check=False)
 assert rechazo_auditoria.returncode!=0 and b'Evento de bitacora operativa no permitido' in rechazo_auditoria.stderr
 for name in ['prueba_reubicacion.sql','prueba_inspeccion_resguardo.sql','prueba_cuarentena.sql','prueba_caducidad.sql','prueba_tramite_caducidad.sql','prueba_cierre_inventario.sql','prueba_importacion_transferencia.sql','prueba_sustitucion.sql']:
  sql(db,pathlib.Path('infra/postgres/v2',name).read_text(encoding='utf-8-sig'))
 sql(db,pathlib.Path('infra/postgres/v2/habilitar-farmacia-central.sql').read_text(encoding='utf-8-sig'))
 z,a,l=[str(uuid.uuid4()) for _ in range(3)]
 sql(db,f"""INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{z}','ZONA-CU09','CENTRAL');
 INSERT INTO almacen.programa_resguardo VALUES('{z}',60,2,8,30,65,true,true,'responsable-demo');
 INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
 SELECT '{a}','ART-CU09','Prueba',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
 INSERT INTO almacen.lote(id,articulo_id,lote) VALUES('{l}','{a}','LOTE-CU09');
 INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES('{a}','{l}','{z}',10);""")
 def conn(service,user,key):
  pw=cfg['principal']['environment'][key].replace('"','""')
  return f'Host=127.0.0.1;Port={cfg[service]["ports"][0]["published"]};Database={db};Username={user};Password="{pw}"'
 a=conn('principal','almacen_admin','POSTGRES_PASSWORD');e=conn('principal','almacen_escritor','ALMACEN_ESCRITOR_PASSWORD');l=conn('replica','almacen_lector','ALMACEN_LECTOR_PASSWORD')
 env=dict(os.environ,ALMACEN_TEST_INTEGRACION='1',ALMACEN_TEST_V2='1',ALMACEN_TEST_CU07='1',ALMACEN_TEST_CU08='1',ALMACEN_TEST_CU12='1',ALMACEN_TEST_CU13='1',ALMACEN_TEST_CU26='1',ALMACEN_TEST_CU27='1',ALMACEN_TEST_CU28='1',ALMACEN_TEST_CU29='1',ALMACEN_TEST_ORIGENES='1',ALMACEN_TEST_EXCEPCIONES='1',
 ALMACEN_TEST_CU09_ZONA=z,ALMACEN_TEST_ESCRITURA=a,ALMACEN_TEST_LECTURA=l,ALMACEN_TEST_ESCRITURA_APLICACION=e,
 ALMACEN_RECEPCION_TEST_ADMIN=a,ALMACEN_RECEPCION_TEST_ESCRITOR=e,ALMACEN_RECEPCION_TEST_LECTOR=l)
 for n in range(40):
  r=sql(db,"SELECT to_regclass('almacen.excepcion_entrega') IS NOT NULL",'replica',False)
  if r.returncode==0 and r.stdout.strip()==b't':break
  time.sleep(.25)
 r=s.run(['dotnet','test','TAIH_Almacen.Api.Test','-c',configuracion,'--no-build','--logger','console;verbosity=normal'],env=env,stdout=s.PIPE,stderr=s.STDOUT)
 out=r.stdout.decode(errors='replace')
 for k,v in cfg['principal']['environment'].items():
  if 'PASSWORD' in k and v:out=out.replace(v,'[oculto]')
 if r.returncode:print('\n'.join(line for line in out.splitlines() if any(x in line for x in ['Exception','Expected:','Actual:','PL/pgSQL','line ','FAIL','Pruebas totales','Correcto:','Con error:']))[-7000:])
 else:print(out[-1000:])
 if r.returncode:raise RuntimeError('Fallo la regresion')
 semilla_ts=pathlib.Path('infra/postgres/v2/datos-prueba-prestamo-ts.sql').read_text(encoding='utf-8-sig')
 sql(db,semilla_ts)
 sql(db,semilla_ts)
 piezas_ts=sql(db,"SELECT count(*) FROM almacen.equipo_hospitalario WHERE numero_inventario='INV-TS-PRUEBA-001'")
 assert piezas_ts.stdout.strip()==b'1','La semilla TS debe ser idempotente'
 # Repetir la semilla despues de un uso no debe devolver o desbloquear la pieza.
 sql(db,"UPDATE almacen.equipo_hospitalario SET bloqueado_revision=true WHERE numero_inventario='INV-TS-PRUEBA-001'")
 sql(db,semilla_ts)
 assert sql(db,"SELECT bloqueado_revision FROM almacen.equipo_hospitalario WHERE numero_inventario='INV-TS-PRUEBA-001'").stdout.strip()==b't'
 print('Semilla TS repetible sin duplicados ni desbloqueo de equipo usado')
 if '--proxy-quirofano' in sys.argv:
  from probar_proxy_quirofano import probar_proxy
  probar_proxy(db,dc,sql)
 print('Nueve scripts SQL aprobados, incluida actualizacion 017 con datos previos y rechazo de duplicados historicos')
finally:
 sql('postgres','DROP DATABASE '+db+' WITH (FORCE)')
 print('Base temporal eliminada')
