"""Ensayo opcional invocado desde la regresión sobre su base temporal."""
import json
import os
import pathlib
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid


def probar_proxy(db, dc, sql):
    if not db.startswith("pendientes_recepcion_"):
        raise ValueError("Se requiere la base temporal de la regresión")
    root = pathlib.Path.cwd()
    area = str(uuid.uuid4())
    cliente = "quirofano-ensayo"
    env = dict(os.environ, ALMACEN_BASE_APLICACION=db, QX_CLIENT_ID=cliente,
               QX_AREA_ID=area, QX_SOLICITANTE_ID=str(uuid.uuid4()), QX_MODULO="QX",
               QX_TEMPORAL="true", ALMACEN_ACCESO_LOCAL="true", ALMACEN_PISO_TEMPORAL="true",
               ALMACEN_TS_TEMPORAL="true")
    seed = (root / "infra/postgres/v2/habilitar-quirofano.sql").read_bytes()
    for _ in range(2):
        subprocess.run(dc + ["exec", "-T", "principal", "psql", "-Xq", "-U", "almacen_admin",
                       "-d", db, "-v", "ON_ERROR_STOP=1", "-v", "area_id="+area, "-v", "modulo=QX"],
                       input=seed, check=True)
    sql(db, (root / "infra/postgres/v2/datos-prueba-piso-hospitalario.sql").read_text("utf-8-sig"))
    principal = subprocess.check_output(dc + ["ps", "-q", "principal"], text=True).strip()
    redes = json.loads(subprocess.check_output(["docker", "inspect", "--format",
                       "{{json .NetworkSettings.Networks}}", principal]))
    red = next(n for n, v in redes.items() if "principal" in v["Aliases"])
    proyecto = "qx-" + uuid.uuid4().hex[:12]
    with tempfile.TemporaryDirectory() as tmp:
        override = pathlib.Path(tmp) / "ensayo.yaml"
        # Los puertos dinámicos y la red privada mantienen el túnel existente independiente.
        override.write_text(f"""
services:
  api:
    image: taih-almacen-qx:prueba
    networks: [default, datos]
    ports: !override ["127.0.0.1::8080"]
  acceso-ts:
    ports: !override ["127.0.0.1::8080"]
networks:
  datos:
    external: true
    name: {red}
""", encoding="utf8")
        compose = ["docker", "compose", "-p", proyecto]
        for archivo in ["compose.almacen-v2.yaml", "compose.aplicacion-local.yaml",
                        "compose.tunel-ts.yaml", "compose.quirofano.yaml", str(override)]:
            compose.extend(["-f", archivo])
        def ejecutar(*args):
            return subprocess.check_output(compose + list(args), env=env, text=True).strip()
        def pedir(base, path, status, token=None, body=None):
            headers = {"Content-Type":"application/json"}
            if token:
                headers["Authorization"] = "Bearer " + token
            req = urllib.request.Request(base+path, headers=headers,
                    data=json.dumps(body).encode() if body is not None else None)
            try:
                response = urllib.request.urlopen(req, timeout=8)
            except urllib.error.HTTPError as exc:
                response = exc
            with response:
                if response.status != status:
                    raise AssertionError(f"{req.get_method()} {path}: esperado {status}, recibido {response.status}")
                if status < 300:
                    return json.load(response)
        try:
            ejecutar("up", "-d", "--no-deps", "--no-build", "api", "frontend", "acceso-ts")
            local = "http://" + ejecutar("port", "api", "8080")
            proxy = "http://" + ejecutar("port", "acceso-ts", "8080")
            for intento in range(40):
                try:
                    pedir(proxy, "/salud", 200)
                    break
                except (OSError, AssertionError):
                    if intento == 39:
                        raise
                    time.sleep(0.5)
            tokens = {p: pedir(local, "/desarrollo/acceso?perfil="+p, 200, body={})["token"]
                      for p in ["quirofano", "piso", "trabajo-social"]}
            qx = tokens["quirofano"]
            ruta = "/api/solicitudes-insumos"
            pedir(proxy, "/desarrollo/acceso?perfil=quirofano", 404, body={})
            pedir(proxy, ruta, 401, body={})
            pedir(proxy, "/api/articulos/ART-CU09", 200, qx)
            pedido = dict(borradorId=str(uuid.uuid4()), areaSolicitanteId=area, moduloOrigen="QX",
                          prioridad="NORMAL", partidas=[dict(clave="ART-CU09", cantidad=5)])
            alta = pedir(proxy, ruta, 201, qx, pedido)
            assert pedir(proxy, ruta, 200, qx, pedido) == alta
            pedir(proxy, ruta, 409, qx, dict(pedido, prioridad="URGENTE"))
            detalle = ruta+"/"+alta["folio"]+"/seguimiento"
            pedir(proxy, detalle, 200, qx)
            pedir(proxy, detalle, 404, tokens["piso"])
            pedir(proxy, "/api/reportes-mantenimiento", 403, qx, {})
            pedir(proxy, "/api/reportes-mantenimiento", 401, body={})
            pedir(proxy, "/api/solicitudes-equipo", 401, body={})
            pedir(proxy, "/api/solicitudes-equipo", 400, tokens["trabajo-social"], {})
            print("Proxy QX: alta, reintento, conflicto, seguimiento, aislamiento y Bearer verificados.")
        finally:
            ejecutar("down", "--volumes")
