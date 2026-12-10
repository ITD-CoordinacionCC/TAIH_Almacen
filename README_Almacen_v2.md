# Almacén v2 con PostgreSQL principal y réplica

Configuración para desarrollo local. Docker crea dos volúmenes bajo el nombre de proyecto de Compose. La primaria inicializa la base `hsp_almacen` y carga el
esquema v2. La réplica arranca de una copia física de la primaria y recibe sus
cambios por streaming. El Compose anterior y sus volúmenes se conservan.
La base nueva comienza con los catálogos iniciales del SQL v2. La incorporación
de datos anteriores necesita una migración aparte.

## 1. Arranque

1. Trabaja desde la carpeta de `TAIH_Almacen.sln`. Mantén
   `compose.almacen-v2.yaml` e `infra/postgres/v2/` en sus ubicaciones.
   Conserva los scripts de Linux con finales de línea LF.
2. Agrega a tu `.env` local los valores de `almacen-v2.env.example`. Si tu
   `.env` ya tiene las contraseñas de administrador, lector y réplica,
   reutilízalas y agrega `ALMACEN_ESCRITOR_PASSWORD`. Evita subir el `.env`
   al repositorio.
3. Ejecuta desde la raíz del repositorio con Docker Desktop iniciado:

```text
docker compose -f compose.almacen-v2.yaml up -d
docker compose -f compose.almacen-v2.yaml ps
```

Usa siempre el mismo nombre de proyecto de Compose para reutilizar los volúmenes.
No alternes `compose.yaml` y `compose.almacen-v2.yaml` en el mismo proyecto
sin revisar antes sus servicios y puertos. No uses `down -v` si necesitas conservar datos.

Espera que ambos servicios aparezcan como saludables. Si falla alguno, revisa:

```text
docker compose -f compose.almacen-v2.yaml logs --tail 60 principal replica
```

Si el puerto local está ocupado, usa `ALMACEN_PUERTO_PRIMARIA` o
`ALMACEN_PUERTO_REPLICA` en el `.env` y ajusta la conexión de la API.

## 2. Configuración de la API

Si la API corre en Windows desde VS Code, conserva las claves de conexión y
cambia sus valores en la configuración local de ASP.NET Core. En la
configuración siguiente, cada marcador de contraseña corresponde a su
variable en el `.env`.

| Clave | Cadena |
|---|---|
| `ConnectionStrings:AlmacenEscritura` | `Host=127.0.0.1;Port=55432;Database=hsp_almacen;Username=almacen_escritor;Password=CONTRASEÑA_ESCRITOR` |
| `ConnectionStrings:AlmacenLectura` | `Host=127.0.0.1;Port=55433;Database=hsp_almacen;Username=almacen_lector;Password=CONTRASEÑA_LECTOR` |

Usa los nombres de clave que realmente lee tu código si están en otra sección de
configuración. El `.env` configura Docker Compose. Configura las conexiones
también en el entorno local de la API. Si ejecutas la API en un contenedor
conectado a la red de este Compose, usa `principal:5432` y `replica:5432`.

Los comandos de MediatR usan `AlmacenEscritura`. Las consultas usan
`AlmacenLectura`. Valida saldos y actualízalos en la misma transacción de la
primaria. La réplica puede tardar en reflejar una escritura.

## 3. Prueba de replicación

Inserta una categoría de prueba en la primaria usando la contraseña del escritor.

```text
docker compose -f compose.almacen-v2.yaml exec principal psql -h 127.0.0.1 -U almacen_escritor -d hsp_almacen -W -v ON_ERROR_STOP=1 -c "SELECT pg_is_in_recovery() AS es_replica; INSERT INTO almacen.categoria (clave, nombre) VALUES ('PRUEBA_CQRS', 'Prueba de replicacion CQRS') ON CONFLICT (clave) DO NOTHING;"
```

Después comprueba que la fila llegó a la réplica usando la contraseña del lector.

```text
docker compose -f compose.almacen-v2.yaml exec replica psql -h 127.0.0.1 -U almacen_lector -d hsp_almacen -W -v ON_ERROR_STOP=1 -c "SELECT pg_is_in_recovery() AS es_replica, current_user; SELECT clave FROM almacen.categoria WHERE clave = 'PRUEBA_CQRS';"
```

Espera `f` en la primaria y `t` en la réplica, con la fila `PRUEBA_CQRS`.
Si la fila aún no aparece, repite la consulta tras unos segundos.

## 4. Integración de los casos de uso

- Las tablas `almacen.entrega_prevista` y `almacen.entrega_prevista_detalle`
  ya están en este esquema inicial. En esta base no hace falta volver a
  ejecutar la migración separada del CU-03.
- Empieza verificando el CU-35. En v2, la tabla `almacen.existencia` guarda
  saldo por artículo, lote y ubicación. La vista
  `almacen.v_existencia_disponible` calcula la disponibilidad. Si el
  repositorio actual del CU-35 consulta otra estructura, alinea su consulta y
  su mapeo antes de usar esta base como predeterminada. Una base recién creada
  todavía necesita existencias de prueba para comprobar que aparecen saldos.
- Luego prueba alta y consulta del CU-03. El esquema incluye tablas,
  restricciones y los permisos necesarios para este flujo. El código de la
  API debe implementar el registro y el comportamiento ante reintentos.

## CU-35 con inventario v2

La API usa el modelo `V2` por defecto para CU-35. Cada base v2 corresponde
a una sola unidad medica; antes de iniciar la API, configura
`Inventario__UnidadMedica` con la clave real de esa unidad. La consulta exige
la misma clave en el parametro `unidad` y rechaza otra unidad. No compartir
una base entre unidades bajo esta configuracion.

La consulta lee `v_existencia_disponible` en la replica. `fisico` es el saldo
de la ubicacion, `reservado` es la reserva activa, `retenido` es la cuarentena
no resuelta y `noSurtible` incluye la retencion y otros bloqueos, como
articulos inactivos o lotes vencidos. `otrosNoSurtibles` excluye la retencion.
El estado filtra por cada componente positivo y `libre` coincide con la vista.
Los cambios de la principal pueden tardar en llegar a la replica.

La configuracion de unidad no modifica la base de datos. La API consulta unicamente el esquema v2.

La [revision de CU-03 a CU-07](docs/revision-recepcion.md) detalla lo implementado,
el comprobante JSON de entradas confirmadas y los pendientes para cerrar las fichas.

El `compose.yaml` del equipo tambien usa PostgreSQL 15, pero utiliza volumenes separados (`principal_equipo_v2` y `replica_equipo_v2`): sus credenciales y arranque son distintos. No alternes los dos Compose en un mismo proyecto sin revisar antes los servicios y los puertos.
