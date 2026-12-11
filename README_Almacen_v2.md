# Almacén v2 con PostgreSQL principal y réplica

## Acuerdos para el equipo

- Ambos archivos Compose usan PostgreSQL 15. `compose.yaml` y
  `compose.almacen-v2.yaml` tienen volúmenes separados, pero comparten los
  puertos predeterminados 55432 y 55433. Ejecuta solo uno a la vez o cambia
  los puertos del entorno v2.
- Cada integrante configura sus propias contraseñas locales usando
  `almacen-v2.env.example` como guía. No compartas ni subas `.env`.
- La migración `003_recepcion_v2.sql` se probó en una base temporal. Revisen
  su contenido y acuerden el procedimiento antes de aplicarla a una base con
  datos.
- Conserva los volúmenes si necesitas los datos: evita `docker compose down -v`.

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
a una sola unidad medica. Para probar localmente, configura la unidad como
`UNIDAD-PRUEBA` en la API y consulta
`GET /api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL`.
`TAIH_Almacen.Api/appsettings.Development.json` establece esa unidad para el
entorno Development; también puedes definir `Inventario__UnidadMedica`.
En otros entornos usa la clave real de la unidad. La consulta exige la misma
clave en el parametro `unidad` y rechaza otra unidad. No compartir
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

## CU-12 Seleccion por rotacion

GET /api/rotacion/{detalle}?diasMinimosDestino=0 consulta la replica para una
partida AUTORIZADA o EN_SURTIDO. La vida util minima se proporciona explicitamente
segun el acuerdo con el destino. Para caducidad se usa FEFO y para los demas
articulos PEPS por primera entrada documentada en la ubicacion.
Los saldos sin movimientos de entrada requieren conciliacion historica antes
de aparecer en la sugerencia. Los empates tienen un orden estable por UUID.
La consulta distribuye la cantidad autorizada pendiente entre los candidatos.
Puede mostrar menos cantidad si el saldo disponible es insuficiente.

POST /api/rotacion/excepciones requiere almacen.rotacion.aprobar. Guarda
operacionId, detalleId, existenciaId, diasMinimosDestino, cantidad y motivo,
junto al responsable autenticado y la fecha de bitacora.
Revalida la elegibilidad y el saldo en la primaria. Un reintento identico devuelve
el mismo identificador; cambiar datos da conflicto. La aprobacion permite
documentar una seleccion alternativa apta y no autoriza vencidos, cuarentena
ni unidades reservadas. Surtimiento debe reservar y volver a validar al
despachar porque una sugerencia o aprobacion no inmoviliza inventario.

La prueba RotacionHttpTests verifica FEFO, distribucion 10+5, vida util minima,
PEPS, cuarentena, reservas, permiso y reintento de aprobacion con bitacora unica.
Activarla requiere ALMACEN_TEST_CU12=1 y conexiones de prueba admin, escritor y
lector, con esquema v2 y migracion 009 aplicada.


## CU-13 Tramites por caducidad

El [recorrido de CU-13](docs/CU13-tramites-caducidad.md) documenta la aceptacion documental,
los permisos, la salida por canje y la reposicion vinculada mediante CU-04.


## CU-26 Inventario fisico

La [guia de CU-26](docs/CU26-inventario-fisico.md) describe la planificacion,
la apertura con foto del saldo y la consulta de movimientos posteriores al corte.


## CU-27 Captura fisica

La [guia de CU-27](docs/CU27-captura-fisica.md) describe las capturas por lote o serie,
las incidencias, las zonas vacias y las diferencias contra el corte.


## CU-28 Investigacion y reconteo

La [guia de CU-28](docs/CU28-investigacion-reconteo.md) documenta el segundo contador,
la evidencia y los movimientos conciliados, preservando el conteo original.


## CU-29 Ajustes y cierre

La [guia de CU-29](docs/CU29-ajustes-cierre.md) documenta la autorizacion,
los ajustes atomicos y el acta persistida del inventario fisico.


## CU-03 y CU-07: pendientes locales de recepcion

La [guia de excepciones y origen documental](docs/CU03-CU07-excepciones-origenes.md)
explica las migraciones 015 y 016, el seguimiento de referencias en excepcion,
la aclaracion con evidencia, donaciones, canjes y revision documental de transferencias.
Incluye permisos, pruebas y acuerdos externos todavia pendientes.


## Integracion con solicitudes y surtimiento

Ver [integracion y migracion 017](docs/integracion-recepcion-surtimiento.md) antes
de combinar CU-07 y CU-25. Ambos usan una sola confirmacion de inventario.
La guia incluye instalacion sin borrar datos y pruebas conjuntas reproducibles.

## CU-40 y CU-36 en una base v2 de desarrollo

La migración [004_apertura_kardex.sql](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/004_apertura_kardex.sql) agrega las actas de apertura y un vínculo opcional entre un movimiento compensatorio y el original. Ambos Compose la incluyen para volúmenes nuevos. Para una base existente, revisar primero el script y acordar su aplicación en la principal. La prueba usa una base temporal y su réplica.

1. Importar el acta con `PUT /api/aperturas/{uuid}`. Requiere el permiso `almacen.apertura.importar` y el UUID del usuario en el token. Ejemplo de cuerpo, con claves ya registradas en el catálogo:

   ```json
   {
     "folio": "ACTA-001",
     "corte": "2026-12-01T08:00:00-06:00",
     "totalActa": 20,
     "partidas": [
       { "articulo": "GASA", "ubicacion": "A-01", "lote": null, "cantidad": 20, "conteo": 20 }
     ]
   }
   ```

   Las cantidades se expresan en unidades base por artículo. La respuesta contiene la lista de errores por partida y el resultado de comparar el total declarado con la suma importada. Para corregir un acta observada, enviar la revisión con otro UUID conservando el folio. La base retiene el intento anterior y permite una única confirmación por folio.

2. Confirmar con `POST /api/aperturas/{uuid}/confirmacion` y el permiso `almacen.apertura.confirmar`. La operación registra quién autorizó, acredita las series nuevas y genera una entrada por partida positiva con la fecha de corte. Reintentar devuelve la confirmación original. Una serie con existencias o movimientos previos requiere conciliación por el flujo de inventario.
3. Consultar en la réplica con `GET /api/kardex?articulo={uuid}&ubicacion={uuid}&desde={fechaISO}&hasta={fechaISO}` y el permiso `almacen.kardex.leer`. La serie es artículo, ubicación y lote. Para artículos con lote, agregar `lote={uuid}`; omitirlo selecciona las existencias sin lote. El intervalo incluye la fecha inicial y excluye la final. La respuesta incluye saldos, entradas, salidas, ajustes con signo y movimientos cronológicos. `compensaId` identifica el original cuando el proceso emisor registra una compensación.
4. Abrir el respaldo de un movimiento con `GET /api/kardex/movimientos/{id}/comprobante`. Para la entrada de apertura, devuelve el acta con su folio, partidas y responsables. CU-35 permite contrastar el saldo físico con `GET /api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave=GASA` cuando la unidad configurada es `UNIDAD-PRUEBA`.

## CU-33 · Desabasto y propuesta de reposición

El reporte se calcula por artículo activo de inventario en toda la unidad médica. Suma las ubicaciones porque el catálogo v2 define el punto de reorden por artículo y las entregas previstas aún no tienen ubicación de destino.

- `GET /api/reabasto/desabasto?unidad=UNIDAD-PRUEBA&considerarEntradas=true` consulta la réplica. Requiere `almacen.reabasto.leer` y devuelve los artículos en punto de reorden o con cantidades autorizadas pendientes de aclarar. Agregar `&clave=GASA` permite revisar un artículo aunque esté por encima del umbral.
- `POST /api/reabasto/propuestas/GASA?unidad=UNIDAD-PRUEBA&considerarEntradas=true` vuelve a evaluar en la principal. Requiere `almacen.reabasto.proponer` y el UUID del operador en el token. Registra la evaluación, el responsable y una alerta de punto de reorden. Mientras siga el mismo faltante, los reintentos actualizan la propuesta con el mismo identificador. Una evaluación posterior que constate recuperación cierra la propuesta. La decisión de solicitar la compra corresponde a CU-34.

La cobertura neta es el saldo libre de CU-35 menos la demanda autorizada que queda por surtir y por reservar. Una reserva activa ya está descontada del saldo libre. Cuando la cobertura llega al punto de reorden o cae por debajo, la propuesta busca recuperar el máximo. Ambos endpoints requieren elegir `considerarEntradas=true` o `false`. Con la política activada se descuentan las partidas pendientes de todas las entregas abiertas, incluyendo las parciales, por la cantidad que falta acreditar. El reporte muestra sus referencias incluso con la política desactivada.

Ejemplo: con 8 libres, punto de reorden 10, máximo 30, demanda sin reserva 0 y 10 en camino, se sugieren **12** si se considera el pedido, o **22** si se excluye. Ambas consultas muestran **8 libres**. Si falta el máximo o hay partidas aprobadas sin cantidad autorizada, el reporte conserva los datos conocidos y devuelve la sugerencia en `null`.

Como indicador de revisión para Planeación, el reporte compara el consumo registrado de los últimos 30 días con los 30 anteriores. La regla inicial marca consumo atípico si el volumen reciente supera el doble del anterior. Si falta historial para la comparación, devuelve `null`. Este indicador no modifica la cantidad propuesta.

La migración [005_desabasto.sql](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/005_desabasto.sql) se incluye en ambos Compose para volúmenes nuevos. Para bases existentes, revisar su aplicación en la principal con el equipo. Los históricos de CU-35, CU-36 y CU-40 se conservan.

## CU-34 · Solicitud y seguimiento del reabasto

Almacén valida la propuesta abierta de CU-33 al solicitar su cantidad sugerida. La API conserva el respaldo de existencias y demanda tal como estaba en ese momento. Las siguientes rutas requieren `?unidad=UNIDAD-PRUEBA` cuando esa es la unidad configurada.

| Operación | Ruta | Permiso |
| --- | --- | --- |
| Solicitar | `PUT /api/reabasto/solicitudes/por-propuesta/{alertaId}` | `almacen.reabasto.gestionar` |
| Registrar seguimiento | `PUT /api/reabasto/solicitudes/{folio}/respuestas/{uuid}` | `almacen.reabasto.gestionar` |
| Consultar en la réplica | `GET /api/reabasto/solicitudes/{folio}` | `almacen.reabasto.leer` |

1. Enviar `canal` y `limiteRespuesta` (fecha futura con zona horaria). La API devuelve un folio `REA-…` y deja el evento `ReabastoSolicitado` en `almacen.outbox_evento` para Compras. Reintentar con la misma propuesta, canal y plazo devuelve el mismo folio. El envío al sistema externo depende del consumidor que acuerden ambos módulos.
2. Al recibir respuesta, registrar el tipo y el identificador externo. Por ejemplo, `{"tipo":"CONFIRMADA","referencia":"OC-148","cantidadConfirmada":5}` indica que Compras confirma **5 en total**. Una actualización posterior indica el nuevo total. Usar el mismo UUID para reintentar la misma operación y uno nuevo para cada novedad.
3. Registrar `RECHAZADA` con `referencia` y `motivo`, o `SIN_RESPUESTA` con `motivo` después del plazo si todavía no hay respuesta. Ambos registros y una confirmación parcial generan el evento `FaltanteReabastoEscalado` por la parte sin cubrir. El responsable puede registrar una nueva respuesta o cerrar la solicitud con `CANCELADA` y su motivo. Las escrituras identifican al responsable con el UUID de su token.
4. En CU-04, enviar el folio `REA-…` en el campo `orden` de cada recepción correspondiente. El seguimiento suma las entradas confirmadas del artículo y muestra sus folios de recepción. Una solicitud de 12 con 5 recibidas muestra 7 pendientes, incluso si Compras ya confirmó las 12. Al acreditar las últimas 7, aparece como `RECIBIDA`. La réplica puede tardar un momento en reflejar la confirmación.

Ambos Compose cargan la [migración 006](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/006_seguimiento_reabasto.sql) al inicializar volúmenes nuevos. Para una base existente, acordar con el equipo su aplicación en la principal después de la migración 005.

## CU-37 · Alertas operativas

Cada instalación atiende la unidad de su base. Para publicar una incidencia, el módulo que la detectó envía `POST /api/alertas` con el permiso `almacen.alertas.gestionar` y el UUID del actor en el token.

```json
{
  "tipo": "RESGUARDO",
  "claveEvento": "TERMOMETRO-02/INC-184",
  "ambito": "Cámara fría 2",
  "responsable": "308e3ccb-ccca-42c2-b6d3-eb7adbcdff59",
  "escalarEn": "2026-12-10T08:15:00-06:00"
}
```

Los tipos admitidos son `VENCIMIENTO`, `DESABASTO`, `RESGUARDO` e `INTEGRACION`. El emisor conserva la misma clave para los avisos de una incidencia. Mientras está abierta, repetir el tipo y la clave devuelve el mismo UUID. Una incidencia crítica lleva el plazo `escalarEn`; al vencer, la API registra el escalamiento y encola el aviso si sigue sin resolución. Omitir el plazo indica una alerta ordinaria. Para CU-33, la propuesta genera automáticamente una alerta de desabasto con su identificador de inventario como clave y el operador de la evaluación como responsable inicial.

| Acción | Ruta | Acceso |
| --- | --- | --- |
| Listar abiertas | `GET /api/alertas` | `almacen.alertas.leer` |
| Consultar por UUID o incluir cerradas | `GET /api/alertas?id={uuid}` o `GET /api/alertas?incluirResueltas=true` | `almacen.alertas.leer` |
| Acusar recibo | `PUT /api/alertas/{uuid}/acuse` | Responsable con `almacen.alertas.gestionar` |
| Resolver después del acuse | `PUT /api/alertas/{uuid}/resolucion` con `{"resolucion":"Temperatura normalizada"}` | Responsable con `almacen.alertas.gestionar` |

Las escrituras y los avisos se guardan en la principal. El listado se lee desde la réplica. Configurar `Alertas__Webhook` en el entorno de la API con la URL del canal acordado. El receptor recibe un POST con `id`, `tipo` y `alerta`; devuelve HTTP 2xx y deduplica por el UUID del aviso. El canal dirige `AlertaAbierta` al responsable y `AlertaCriticaEscalada` al destinatario de escalamiento. Si falta el canal o falla la entrega, el seguimiento conserva el último error y el número de intentos. La API vuelve a intentar a partir de un minuto mientras está en ejecución.

Ambos Compose incluyen la [migración 007](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/007_alertas_operativas.sql) para volúmenes nuevos. En bases existentes, revisar su aplicación después de la 006. La migración también incorpora las propuestas de CU-33 que estén abiertas.

## CU-39 · Consultar bitácora y evidencias

Cada API consulta la bitácora de su unidad en la réplica. El auditor necesita el permiso `almacen.auditoria.leer`. Por ejemplo, `GET /api/bitacora?folio=REA-12` devuelve la solicitud, las respuestas de Compras, las referencias de integración y los eventos de las recepciones que llevan ese folio en su campo `orden`. La réplica puede tardar en reflejar una operación recién confirmada.

- Los filtros `folio`, `actor` (UUID), `desde` y `hasta` se pueden combinar. El intervalo incluye la fecha inicial y excluye la final. Usar fechas ISO con zona horaria. Los resultados se ordenan por fecha e identificador. La página predeterminada contiene hasta 100 eventos. Se puede elegir `limite` entre 1 y 200 y avanzar con `desplazamiento`.
- Cada evento identifica su origen, operación, actor, fecha disponible y detalle registrado. En los avisos de integración, el detalle conserva el identificador externo o de correlación cuando existe. Los eventos automáticos pueden tener actor nulo. El folio del conteo permite localizar los eventos de solicitud y autorización de cada partida. Al integrar CU-29, el equipo de conteos debe guardar el UUID del solicitante autenticado en `conteo_detalle.ajuste_solicitado_por` y el del aprobador en `ajuste_autorizado_por`.
- Para reportar un comprobante ausente, enviar `PUT /api/bitacora/{evento}/adjuntos-faltantes/{uuid}` con `{"referencia":"Acta firmada de conteo"}`. Requiere además `almacen.auditoria.reportar` e identidad de usuario en el token. La incidencia conserva el ID del evento original. Reintentar con el mismo identificador, usuario y contenido devuelve la misma incidencia.

Ambos Compose incluyen la [migración 008](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/008_bitacora.sql). En bases con datos, revisar su aplicación en la principal junto con la actualización de la API. La migración recupera los antecedentes disponibles y protege la bitácora de escrituras directas del rol operativo. Los detalles con `reconstruido=true` reflejan la información disponible al migrar. Las fechas históricas desconocidas se conservan nulas. Los eventos posteriores se guardan dentro de la transacción de origen.

## CU-41 · Operación en contingencia

1. Durante la caída, usar el [formato físico de contingencia](docs/formato-contingencia.md). El folio controlado identifica una recepción o salida. Registrar la hora física, el responsable, la contraparte, las cantidades en unidades base y el saldo final por artículo, ubicación y lote.
2. Al recuperar el sistema, enviar `PUT /api/contingencias/{folioFisico}` con el permiso `almacen.contingencia.capturar`. La API registra la hora de captura y el usuario del token por separado del responsable de la operación física. Ejemplo de transcripción:

   ```json
   {
     "tipo": "RECEPCION",
     "fechaFisica": "2026-12-09T07:10:00-06:00",
     "responsableFisico": "b324e2e3-4e99-49a8-8271-819836bc96a2",
     "contraparte": "Proveedor de material de curación",
     "partidas": [{ "articulo": "GASA", "ubicacion": "A-01", "lote": "L-82", "cantidad": 8, "saldoFinal": 18 }]
   }
   ```

3. Localizar el comprobante digital de `RECEPCION` o `SALIDA`. Si la operación física todavía necesita contabilizarse, usar el flujo ordinario correspondiente del almacén y conservar el folio que genera. CU-41 coteja las entradas o salidas contabilizadas con el papel. La comparación usa el saldo registrado al finalizar ese movimiento, incluso si luego hubo más actividad en la ubicación.
4. Jefatura envía `PUT /api/contingencias/{folioFisico}/conciliacion` con `{"folioDigital":"REC-184"}` y permiso `almacen.contingencia.conciliar`. Recibe `CONCILIADA` también al repetir el mismo vínculo. Un HTTP 409 con `DOCUMENTO_PENDIENTE` o `MOVIMIENTO_PENDIENTE` permite reintentar cuando exista el comprobante contabilizado. Una diferencia o un folio reutilizado con otros datos queda en la bandeja de incidencias. Jefatura y soporte contrastan los comprobantes y tramitan la corrección por el flujo autorizado. Si se eligió un documento equivocado, se puede reintentar con el correcto antes de la conciliación definitiva.
5. Consultar la réplica con `GET /api/contingencias?folio={folioFisico}` o revisar la bandeja con `GET /api/contingencias?conIncidencias=true` y permiso `almacen.contingencia.leer`. La bandeja conserva las incidencias aunque después se concilie el folio. Cada página admite hasta 100 registros y se recorre con `desplazamiento`. CU-39 muestra la captura, las discrepancias y el vínculo definitivo entre ambos folios.

Ambos Compose incluyen la [migración 009](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/009_contingencia.sql) para volúmenes nuevos. En bases existentes, revisar con el equipo su aplicación después de la 008. Los registros anteriores conservan sus referencias y requieren revisión si carecen del tipo de operación.

## CU-43 · Restaurar y conciliar

El [procedimiento de recuperación](docs/recuperacion-cu43.md) explica cómo restaurar en una base aislada, cotejar folios posteriores al corte, medir RTO/RPO y dejar evidencia de la autorización. Requiere un respaldo confiable y los objetivos acordados por la unidad.

## CU-45 · Fichas de consumo previsto

Planeación configura una ficha por tipo de atención del catálogo de la unidad. El tipo identifica el servicio. Cada versión tiene un UUID, una fecha inicial y una unidad de atención entre `CONSULTA`, `PROCEDIMIENTO`, `EPISODIO` y `DIA_CAMA`.

1. Con `almacen.consumo.configurar`, enviar `PUT /api/fichas-consumo/{uuid}`. El cuerpo incluye `tipoAtencionId`, `unidad`, `vigenteDesde` (AAAA-MM-DD), `criticos` (los UUID de todos los artículos requeridos según el servicio) y `consumos` (por ejemplo, `[{"articuloId":"<UUID del insumo>","cantidad":2}]`). Cada cantidad expresa unidades base por atención. El borrador conserva los críticos pendientes con cantidad nula y se puede completar con el mismo UUID.
2. Con `almacen.consumo.aprobar`, enviar `PUT /api/fichas-consumo/{uuid}/aprobacion` con `{"evidenciaClinica":"ACTA-DEL-SERVICIO"}`. La API verifica que todos los insumos declarados tengan consumos positivos y conserva quién aprobó, cuándo y la referencia de la validación clínica.
3. Con `almacen.consumo.leer`, consultar la réplica en `GET /api/fichas-consumo/vigente/{tipoAtencionId}?fecha=2026-12-10`, o recuperar una versión concreta en `GET /api/fichas-consumo/{uuid}`. Para cambiar el consumo aprobado, crear otro UUID con vigencia posterior. CU-46 puede conservar el UUID usado en cada cálculo.

Ambos Compose incluyen la [migración 010](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/010_consumo_previsto.sql) para volúmenes nuevos. En una base existente, revisar su aplicación después de la 009. La vista de capacidad conserva los consumos previos de cada tipo hasta que entre en vigor su primera ficha aprobada. Los datos anteriores carecen de unidad de atención y fecha de aprobación verificables para generar una versión histórica automática.

## CU-46 · Capacidad respaldada por insumos

`GET /api/capacidad/{tipoAtencionId}?desde=AAAA-MM-DD&hasta=AAAA-MM-DD` requiere `almacen.capacidad.leer`. Las dos fechas son inclusivas. La consulta lee de la réplica las existencias actuales de la unidad para un horizonte que comienza hoy o después. Informa servicio, versión de la ficha de CU-45, unidad de atención, fecha de corte, capacidad y todos los insumos que empatan como limitantes.

Para cada insumo crítico se usan unidades base. Se excluyen ubicaciones inactivas, existencias no surtibles, cuarentenas, reservas y lotes que vencen durante el horizonte. Del saldo ordinario se descuenta también la parte autorizada pendiente de surtir que aún carece de reserva. Se redondea hacia abajo la capacidad de cada insumo y se toma la menor. Con 80 unidades de A a 2 por atención y 30 de B a 1, se pueden respaldar 30 atenciones y B es el limitante. El dato representa la cobertura compartida de Almacén para ese servicio. Consultar dos servicios por separado no les asigna inventario.

El catálogo identifica las ubicaciones dedicadas a contingencia mediante `almacen.ubicacion.para_contingencia`. Todas inician como ordinarias y Almacén debe clasificar las dedicadas a contingencia. Su disponibilidad elegible se informa por separado en `capacidadContingencia`. Una ficha ausente, un cambio de versión dentro del horizonte o un compromiso aprobado sin cantidad deja la capacidad en `null` con su motivo. Si cambia la versión, consultar ventanas que usen una sola ficha.

## CU-42 · Supervisión y reproceso de integraciones

- `GET /api/integraciones` consulta la réplica con `almacen.integraciones.leer`. Admite `folio`, `id`, `estado` y `desplazamiento`. Los estados son `PENDIENTE`, `ERROR`, `ESCALADO` y `ENTREGADO`. Cada intento nuevo conserva fecha, resultado, diagnóstico, acuse disponible y operador. Los intentos previos a la migración conservan el contador y error que ya tenía la bandeja.
- `POST /api/integraciones/{id}/reintentos` requiere `almacen.integraciones.reprocesar` y el UUID del operador en el token. El resultado informa si se obtuvo acuse. Dos operadores que reintenten simultáneamente se coordinan por evento. Reintentar un evento entregado devuelve su resultado. El reproceso lee el evento original y escribe exclusivamente el seguimiento del envío.
- Configurar en el entorno de la API `Integraciones__Destinos__REABASTO` o `Integraciones__Destinos__EQUIPO` con la URL acordada para cada contraparte. El receptor recibe un POST con `id`, `tipo`, `version`, `agregadoId`, `correlacion` y `datos`. El encabezado `Idempotency-Key` lleva el mismo UUID del evento en todos los envíos. La contraparte debe deduplicar ese UUID en la transacción de negocio y devolver un HTTP 2xx con `{"eventoId":"<mismo UUID>"}`, incluso si ya lo había aplicado. CU-37 conserva su canal `Alertas__Webhook`, su formato y su acuse HTTP 2xx.
- Si se pierde el acuse o llega con otro UUID, el envío queda en `ERROR`. Los rechazos HTTP 400, 409 y 422 quedan en `ESCALADO` para que soporte y el responsable del dato revisen el folio. Después de corregir la dependencia en destino pueden reintentar el mismo evento. Si debe cambiar el contenido de negocio, corresponde al flujo de origen emitir la corrección. Las alertas mantienen su reintento automático ante fallos transitorios. Los demás grupos se reprocesan por la ruta de soporte.

La [migración 011](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/011_capacidad_integraciones.sql) está incluida en ambos Compose para volúmenes nuevos. En bases existentes, coordinar su aplicación después de la 010 y antes de desplegar la API.

## CU-44 · Importar y publicar la demanda histórica

Hospital entrega conteos agregados por tipo de atención, servicio y período. Planeación y la fuente acuerdan qué evento cuenta, la versión de esa definición y la zona horaria del corte. El tipo de atención pertenece a un servicio del catálogo. Las fechas inicial y final son inclusivas.

1. Enviar `PUT /api/demanda/tipos/{tipoAtencionId}/versiones/1?desde=2025-01-01&hasta=2025-01-31` con `almacen.demanda.importar`. Ejemplo de un corte:

   ```json
   {
     "origen": "Hospital",
     "unidad": "CONSULTA",
     "definicion": "CONSULTA-CERRADA-v1",
     "zonaHoraria": "America/Mexico_City",
     "totalInformado": 100,
     "derechohabientes": 70,
     "noDerechohabientes": 20,
     "pendientes": 10,
     "vinculos": []
   }
   ```

2. La respuesta incluye el UUID del corte. Reenviar la misma versión y contenido devuelve el mismo UUID. Una cifra desconocida se envía como `null`; el valor `0` expresa un cero observado. Un corte incompleto se conserva para revisión. En una importación completa, los tres grupos deben sumar el total de la fuente. Las unidades admitidas son `CONSULTA`, `PROCEDIMIENTO`, `EGRESO`, `EPISODIO` y `DIA_CAMA`.
3. Enviar `PUT /api/demanda/cortes/{id}/publicacion` con `almacen.demanda.publicar` y la identidad del operador. La primera publicación establece unidad, definición y zona horaria comparables para ese tipo. Una definición distinta corresponde a otro tipo de atención. La corrección de un período conserva las mismas fechas, usa una versión superior y sólo sustituye a la vigente al publicarse. Los períodos publicados del mismo tipo tienen que ser disjuntos o coincidir exactamente para una corrección.
4. `GET /api/demanda/cortes/{id}` recupera la versión exacta en la réplica con `almacen.demanda.leer`. Los antecedentes de la tabla original quedan como versión 0 con estado `LEGADO_INCOMPLETO` porque carecen de total declarado y definición verificable.

## CU-49 · Cobertura y consumo por grupo

`GET /api/demanda/servicios/{servicioId}/cobertura?desde=2025-01-01&hasta=2025-01-31` lee la réplica con `almacen.demanda.leer`. Consultar las fechas exactas del corte. La respuesta muestra la versión vigente por tipo de atención, el denominador, los tres conteos y su participación porcentual. Un total cero deja los porcentajes en `null`. Una lista vacía indica que no hay un corte vigente de ese servicio para las fechas solicitadas.

- **Consumo real atribuido.** Si la fuente puede identificar el grupo administrativo de un consumo ya registrado, incluye en `vinculos` un objeto con `eventoId` (el UUID externo de `consumo_reportado`) y `grupo` (`DERECHOHABIENTE`, `NO_DERECHOHABIENTE` o `PENDIENTE`). Al publicar se validan el servicio, la fecha local del evento y que el grupo tenga demanda. Cada evento puede pertenecer a un solo corte vigente. El reporte conserva cantidades, unidades y referencias de estos eventos. Una entrega departamental sin vínculo queda fuera de este subtotal. Si faltan vínculos del grupo, `consumoRealAtribuido` es `null`.
- **Consumo estimado por ficha.** La cantidad observada de atenciones del grupo se multiplica por el consumo de cada artículo de la ficha de CU-45. La publicación conserva el UUID de la ficha aprobada que cubre todo el período y coincide con su unidad de atención. Si falta esa ficha o cambia durante el corte, `consumoEstimadoPorFicha` es `null`. Las cifras reales y estimadas se presentan por separado. La consulta deja intactos el inventario y las prioridades clínicas.

Ambos Compose incluyen la [migración 012](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/012_demanda_historica.sql) al inicializar volúmenes nuevos. Para bases existentes, acordar su aplicación en la principal después de la 011.

## CU-47 · Avisar a los servicios de un déficit de capacidad

El responsable de turno o el sistema autorizado solicita una evaluación con `PUT /api/capacidad/deficit/{operacionUuid}?tipo={tipoAtencionId}&desde=AAAA-MM-DD&hasta=AAAA-MM-DD`. Requiere `almacen.capacidad.alertar` y el UUID del actor en el token. El tipo identifica el servicio. El horizonte y la unidad de la demanda prevista deben coincidir con los de CU-46. Enviar un nuevo UUID para recalcular con saldos actuales y conservar el mismo UUID al reintentar una solicitud.

```json
{
  "demandaPrevista": 45,
  "claveTurno": "MATUTINO",
  "fuentePronostico": "URG-GUARDIA-01",
  "almacen": "10000000-0000-4000-8000-000000000001",
  "abasto": "10000000-0000-4000-8000-000000000002",
  "jefatura": "10000000-0000-4000-8000-000000000003",
  "escalarA": "10000000-0000-4000-8000-000000000004",
  "minutosAcuse": 15
}
```

Los UUID y el plazo del ejemplo son datos de ensayo. Urgencias define la clave de turno, el pronóstico agregado de su guardia, su referencia, el destinatario de jefatura, el contacto de escalamiento y el plazo. Usar claves distintas para guardias del mismo día que se evalúan por separado. Almacén y Abasto aportan sus responsables. El canal autorizado de CU-37 (`Alertas__Webhook`) debe poder dirigir cada mensaje por `destinatarioId`. La entrega HTTP y el acuse del responsable se registran por separado.

- **Resultado.** La respuesta devuelve el ID de evaluación. `GET /api/capacidad/deficit/{id}` requiere `almacen.capacidad.leer` y consulta la réplica. Con demanda de 45 y capacidad ordinaria de 30, la brecha es de 15 atenciones equivalentes. El aviso incluye servicio, tipo, horizonte, corte, limitantes, saldo alternativo por artículo y próxima entrega prevista con cantidad pendiente, si existe. La fecha prevista indica la siguiente reposición conocida; puede cubrir sólo parte del faltante.
- **Pronóstico desconocido.** Enviar `demandaPrevista: null` cuando falte el dato. Una evaluación incierta identifica lo que falta y conserva la brecha en `null`. Un insumo crítico con saldo ordinario cero genera un aviso de quiebre incluso sin pronóstico. CU-44 aporta históricos; el servicio indica la cifra prevista y la fuente que la respalda.
- **Seguimiento.** Un déficit, quiebre o incertidumbre genera tres avisos de CU-37, uno para Almacén, otro para Abasto y otro para la jefatura del servicio. Cada responsable acusa con `PUT /api/alertas/{id}/acuse` y permiso `almacen.alertas.gestionar`. Al vencer el plazo, los avisos vigentes sin acuse se escalan a la persona indicada en `escalarA`. CU-42 muestra el historial de entrega y admite reprocesar fallos.
- **Reevaluación.** Si coinciden pronóstico, situación de los insumos y ruta de turno, la API devuelve la evaluación vigente y conserva sus acuses. Ante un cambio relevante, conserva la anterior como antecedente y sustituye sus avisos pendientes. Los envíos sustituidos figuran en CU-42 como `SUSTITUIDO`. Una evaluación cubierta queda disponible para consulta sin generar avisos. Este flujo opera exclusivamente sobre registros de planeación y alertas.

Ambos Compose incluyen la [migración 013](TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/013_deficit_capacidad.sql) para volúmenes nuevos. En bases existentes, revisar con el equipo su aplicación en la principal después de la 012.
