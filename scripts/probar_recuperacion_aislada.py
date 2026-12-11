"""Ensayo CU-43 en Windows con Docker/PostgreSQL 15 y PowerShell.

Crea una base de origen temporal y una instancia de recuperacion separada,
sin volumen persistente. No restaura ni modifica hsp_almacen. Ejecuta el
Restaurar-Almacen.ps1 original usando clientes PostgreSQL 15 del contenedor.
"""
import hashlib
import json
import os
from pathlib import Path
import secrets
import subprocess
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
os.chdir(ROOT)
OUT = ROOT / "TestResults" / "recuperacion-aislada"
OUT.mkdir(parents=True, exist_ok=True)
COMPOSE = ["docker", "compose", "-f", "compose.almacen-v2.yaml"]


def run(args, data=None, check=True, env=None):
    result = subprocess.run(args, input=data, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE, env=env)
    if check and result.returncode:
        raise RuntimeError(result.stderr.decode(errors="replace"))
    return result


def source_sql(database, query):
    query = "\n".join(line for line in query.splitlines()
                      if line.strip() != r"\connect hsp_almacen")
    if any(line.lstrip().startswith(chr(92)) for line in query.splitlines()):
        raise RuntimeError("Metacomando inesperado fuera de la base temporal")
    return run(COMPOSE + ["exec", "-T", "principal", "psql", "-XqAt",
                          "-v", "ON_ERROR_STOP=1", "-U", "almacen_admin", "-d", database],
               query.encode()).stdout


source = "ensayo_recuperacion_" + uuid.uuid4().hex[:12]
container = "almacen-recuperacion-" + uuid.uuid4().hex[:12]
created_source = False
created_container = False
try:
    source_sql("postgres", "CREATE DATABASE " + source)
    created_source = True
    migrations = ROOT / "TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones"
    files = [ROOT / "infra/postgres/v2/esquema.sql",
             *sorted(migrations.glob("00[3-9]_*.sql")),
             *sorted(migrations.glob("01[0-9]_*.sql")),
             *sorted(migrations.glob("02[0-6]_*.sql"))]
    for file in files:
        source_sql(source, file.read_text(encoding="utf-8-sig"))
        if file.name == 'esquema.sql':
            # Mismo orden que una instalacion: permisos base y despues restricciones de migraciones.
            # No se alteran roles, claves ni permisos de hsp_almacen.
            source_sql(source, f"""GRANT CONNECT ON DATABASE {source} TO almacen_lector,almacen_escritor;
                GRANT USAGE ON SCHEMA almacen TO almacen_lector,almacen_escritor;
                GRANT SELECT ON ALL TABLES IN SCHEMA almacen TO almacen_lector;
                GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA almacen TO almacen_escritor;
                GRANT USAGE,SELECT ON ALL SEQUENCES IN SCHEMA almacen TO almacen_escritor;""")
    # Una apertura real produce un saldo con soporte que el verificador puede conciliar.
    article, location, actor, opening = [str(uuid.uuid4()) for _ in range(4)]
    source_sql(source, f"""
        INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
          SELECT '{article}','REST-ART','Articulo de restauracion',id,'PZA'
          FROM almacen.categoria WHERE clave='CURACION';
        INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{location}','REST-ZONA','CENTRAL');
        SELECT almacen.revisar_apertura('{opening}','REST-ACTA',now(),20,
          '[{{"articulo":"REST-ART","ubicacion":"REST-ZONA","lote":null,"cantidad":20,"conteo":20}}]', '{actor}');
        SELECT almacen.confirmar_apertura('{opening}','{actor}');
    """)
    source_sql(source, (ROOT / 'scripts/recuperacion_equipo_fixture.sql').read_text(encoding='utf-8'))
    fingerprint = source_sql(source, (ROOT / 'scripts/recuperacion_equipo_huella.sql').read_text(encoding='utf-8')).decode().strip()
    assert len(fingerprint) == 64
    dump = run(COMPOSE + ["exec", "-T", "principal", "pg_dump", "-Fc", "--no-owner",
                          "-U", "almacen_admin", "-d", source]).stdout
    backup = OUT / "ensayo.dump"
    backup.write_bytes(dump)
    digest = hashlib.sha256(dump).hexdigest()
    control = OUT / "folios.json"
    control.write_text(json.dumps([
        {'tipo':'APERTURA','folio':'REST-ACTA'},
        {'tipo':'PRESTAMO_EQUIPO','folio':'EQ-REST-001'},
        {'tipo':'MANTENIMIENTO','folio':'MANT-REST-1'},
        {'tipo':'MANTENIMIENTO','folio':'MANT-REST-2'},
        *({'tipo':'REVISION_EQUIPO','folio':str(uuid.UUID(hashlib.md5(('cu43:revision:'+decision).encode()).hexdigest()))}
          for decision in ['MANTENIMIENTO','APTO'])
    ]), encoding="utf-8")
    password = secrets.token_hex(24)
    run(["docker", "run", "--rm", "-d", "--name", container,
         "--env", "POSTGRES_PASSWORD=" + password,
         "--mount", f"type=bind,source={ROOT},target=/work,readonly",
         "--tmpfs", "/var/lib/postgresql/data", "postgres:15"])
    created_container = True
    for _ in range(100):
        # El servidor provisional de inicializacion solo escucha por socket.
        # Esperar TCP evita tomarlo por la instancia definitiva y competir con su reinicio.
        ready = run(["docker", "exec", container, "pg_isready", "-h", "127.0.0.1", "-U", "postgres"], check=False)
        if ready.returncode == 0:
            break
        time.sleep(.2)
    else:
        raise RuntimeError("La instancia aislada no inicio")
    run(["docker", "exec", container, "psql", "-U", "postgres", "-v", "ON_ERROR_STOP=1",
         "-c", "CREATE ROLE almacen_admin; CREATE ROLE almacen_lector; CREATE ROLE almacen_escritor;"])
    # Las funciones de PowerShell solo adaptan rutas y transporte. Los binarios
    # pg_restore/createdb/psql son los 15 originales; el script de negocio no se altera.
    wrapper = OUT / "ejecutar-ensayo.ps1"
    wrapper.write_text(r"""
$ErrorActionPreference='Stop'
$script:root=$env:ENSAYO_ROOT
$script:container=$env:ENSAYO_CONTAINER
function Invoke-Cliente15([string]$comando,[object[]]$argumentos) {
    $lista=[Collections.Generic.List[string]]::new()
    for($i=0;$i -lt $argumentos.Count;$i++) {
        if($argumentos[$i] -in @('-h','-p')) { $i++; continue }
        $lista.Add(([string]$argumentos[$i]).Replace([string]$env:ENSAYO_ROOT,[string]'/work').Replace([string]'\',[string]'/'))
    }
    $vars=[Collections.Generic.List[string]]::new()
    foreach($v in Get-ChildItem Env:CU43_*) { $vars.Add('-e'); $vars.Add($v.Name) }
    & docker exec -i @vars $env:ENSAYO_CONTAINER $comando -U postgres @lista
    Set-Variable -Name LASTEXITCODE -Value $LASTEXITCODE -Scope Global
}
function global:createdb { Invoke-Cliente15 'createdb' $args }
function global:pg_restore { Invoke-Cliente15 'pg_restore' $args }
function global:psql { Invoke-Cliente15 'psql' $args }
$restaurar=Join-Path $script:root 'infra/postgres/recuperacion/Restaurar-Almacen.ps1'
$backup=Join-Path $script:root 'TestResults/recuperacion-aislada/ensayo.dump'
$control=Join-Path $script:root 'TestResults/recuperacion-aislada/folios.json'
$corte=[datetimeoffset]::UtcNow.AddSeconds(-10)
$inicio=[datetimeoffset]::UtcNow
$hash=(Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash
# La deteccion de hash incorrecto debe ocurrir ANTES de crear una base.
$rechazoHash=$false
try { & $restaurar -Puerto 5432 -Respaldo $backup -Sha256 ('0'*64) -Corte $corte -InicioIncidente $inicio -RpoSegundos 120 -RtoSegundos 300 -ControlFolios $control -Incidente 'ENSAYO-HASH' }
catch { if($_.Exception.Message -notmatch 'hash incorrecto') { throw }; $rechazoHash=$true }
if(!$rechazoHash) { throw 'Se acepto un hash incorrecto' }
$salida=@(& $restaurar -Puerto 5432 -Respaldo $backup -Sha256 $hash -Corte $corte -InicioIncidente $inicio -RpoSegundos 120 -RtoSegundos 300 -ControlFolios $control -Incidente 'ENSAYO-CU43')
$informe=($salida | Where-Object { $_ -is [string] -and $_.TrimStart().StartsWith('{') } | Select-Object -Last 1) | ConvertFrom-Json
if(!$informe -or $informe.estado -ne 'PENDIENTE_AUTORIZACION') { throw 'La restauracion no quedo lista para revision' }
$base=$informe.base
$huella=@(& psql -XqAt -v ON_ERROR_STOP=1 -d $base -f (Join-Path $script:root 'scripts/recuperacion_equipo_huella.sql')) | Select-Object -Last 1
if($LASTEXITCODE -or $huella -ne $env:ENSAYO_HUELLA) { throw 'Los datos o permisos de equipos no coinciden con el origen' }
$null=& psql -XqAt -v ON_ERROR_STOP=1 -d $base -f (Join-Path $script:root 'scripts/recuperacion_equipo_validar.sql')
if($LASTEXITCODE) { throw 'Fallo la verificacion funcional de equipos restaurados' }
$huellaPosterior=@(& psql -XqAt -v ON_ERROR_STOP=1 -d $base -f (Join-Path $script:root 'scripts/recuperacion_equipo_huella.sql')) | Select-Object -Last 1
if($LASTEXITCODE -or $huellaPosterior -ne $huella) { throw 'El reintento o la prueba transaccional alteraron los datos restaurados' }
$salida=@(& $restaurar -Puerto 5432 -BaseRecuperada $base -Autoriza 'RESPONSABLE-ENSAYO' -Acta 'ACTA-ENSAYO')
$autorizado=($salida | Where-Object { $_ -is [string] -and $_.TrimStart().StartsWith('{') } | Select-Object -Last 1) | ConvertFrom-Json
if($autorizado.estado -ne 'REAPERTURA_AUTORIZADA') { throw 'No se pudo autorizar la reapertura' }
function Probar-RechazoEquipo([string]$alterar,[string]$reparar) {
    $null=& psql -XqAt -v ON_ERROR_STOP=1 -d $base -c $alterar
    if($LASTEXITCODE) { throw 'Fallo la preparacion de inconsistencia de equipo' }
    $rechazo=$false
    try { $null=& $restaurar -Puerto 5432 -BaseRecuperada $base -Autoriza 'RESPONSABLE-ENSAYO' -Acta 'ACTA-INVALIDA' }
    catch { if($_.Exception.Message -notmatch 'Reapertura bloqueada') { throw }; $rechazo=$true }
    if(!$rechazo) { throw 'Se permitio reabrir con equipos inconsistentes' }
    $null=& psql -XqAt -v ON_ERROR_STOP=1 -d $base -c $reparar
    if($LASTEXITCODE) { throw 'Fallo la correccion de la inconsistencia sintetica' }
    $salidaRevisada=@(& $restaurar -Puerto 5432 -BaseRecuperada $base)
    $revisada=($salidaRevisada | Where-Object { $_ -is [string] -and $_.TrimStart().StartsWith('{') } | Select-Object -Last 1) | ConvertFrom-Json
    if($revisada.estado -ne 'PENDIENTE_AUTORIZACION') { throw 'La correccion no recupero la consistencia' }
    return $rechazo
}
$rechazoReserva=Probar-RechazoEquipo "UPDATE almacen.equipo_hospitalario SET estado_custodia='ALMACEN' WHERE numero_inventario='INV-REST-RESERVADO'" "UPDATE almacen.equipo_hospitalario SET estado_custodia='RESERVADO' WHERE numero_inventario='INV-REST-RESERVADO'"
$rechazoRetorno=Probar-RechazoEquipo "UPDATE almacen.equipo_hospitalario SET bloqueado_revision=false WHERE numero_inventario='INV-REST-RETORNO'" "UPDATE almacen.equipo_hospitalario SET bloqueado_revision=true WHERE numero_inventario='INV-REST-RETORNO'"
$rechazoDictamen=Probar-RechazoEquipo "UPDATE almacen.revision_equipo_devuelto SET resultado=jsonb_set(resultado,'{version}','9999') WHERE decision='APTO'" "UPDATE almacen.revision_equipo_devuelto SET resultado=jsonb_set(resultado,'{version}',to_jsonb(version_origen+1)) WHERE decision='APTO'"
$rechazoFoliosEquipo=Probar-RechazoEquipo "INSERT INTO recuperacion.control VALUES('PRESTAMO_EQUIPO','NO-PRESTAMO'),('MANTENIMIENTO','NO-REPORTE'),('REVISION_EQUIPO','NO-DICTAMEN')" "DELETE FROM recuperacion.control WHERE folio IN ('NO-PRESTAMO','NO-REPORTE','NO-DICTAMEN')"
# Un saldo alterado y un folio pendiente deben impedir una reapertura posterior.
& psql -XqAt -v ON_ERROR_STOP=1 -d $base -c "UPDATE almacen.existencia SET cantidad=cantidad+1; INSERT INTO recuperacion.control VALUES('SALIDA','NO-EXISTE');"
$rechazoSaldo=$false
try { & $restaurar -Puerto 5432 -BaseRecuperada $base -Autoriza 'RESPONSABLE-ENSAYO' -Acta 'ACTA-ENSAYO-2' }
catch { if($_.Exception.Message -notmatch 'Reapertura bloqueada') { throw }; $rechazoSaldo=$true }
if(!$rechazoSaldo) { throw 'Se permitio reabrir con saldos/folios inconsistentes' }
# Restaurar la coherencia y comprobar que incumplir RPO/RTO tambien bloquea.
& psql -XqAt -v ON_ERROR_STOP=1 -d $base -c "UPDATE almacen.existencia SET cantidad=cantidad-1; DELETE FROM recuperacion.control WHERE folio='NO-EXISTE'; UPDATE recuperacion.expediente SET objetivo_rpo=0,objetivo_rto=1;"
$rechazoObjetivos=$false
try { & $restaurar -Puerto 5432 -BaseRecuperada $base }
catch { if($_.Exception.Message -notmatch 'Reapertura bloqueada') { throw }; $rechazoObjetivos=$true }
if(!$rechazoObjetivos) { throw 'Se ignoraron los objetivos de recuperacion' }
@{hashVerificado=$rechazoHash;restauracion=$informe;reapertura=$autorizado;rechazoSaldoYFolios=$rechazoSaldo;rechazoRpoRto=$rechazoObjetivos;
  migracionesHasta=26;huellaEquipos=$huella;datosYPermisosPreservados=$true;reintentoYRevisionTransaccional=$true;
  rechazoReservaInconsistente=$rechazoReserva;rechazoRetornoSinDictamen=$rechazoRetorno;rechazoDictamenAlterado=$rechazoDictamen;rechazoFoliosEquipo=$rechazoFoliosEquipo} |
    ConvertTo-Json -Depth 15 | Set-Content -LiteralPath (Join-Path $script:root 'TestResults/recuperacion-aislada/resultado.json') -Encoding UTF8
Write-Output 'APROBADO CU-43: respaldo, restauracion, consistencia, autorizacion y rechazo de hash/saldos/folios/objetivos invalidos.'
""", encoding="utf-8")
    env = dict(os.environ, ENSAYO_ROOT=str(ROOT), ENSAYO_CONTAINER=container, ENSAYO_HUELLA=fingerprint)
    result = run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(wrapper)],
                 check=False, env=env)
    log = (result.stdout + result.stderr).decode(errors="replace")
    (OUT / "ensayo.log").write_text(log, encoding="utf-8")
    if result.returncode:
        raise RuntimeError(log[-5000:])
    print("APROBADO CU-43. Evidencia en TestResults/recuperacion-aislada/resultado.json")
    print("SHA256 del respaldo:", digest)
finally:
    try:
        if created_source:
            source_sql("postgres", "DROP DATABASE " + source + " WITH (FORCE)")
    finally:
        if created_container:
            run(["docker", "stop", container], check=False)
    print("Recursos temporales retirados; hsp_almacen sin cambios.")
