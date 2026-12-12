# Datos y contrato para la prueba de integración de Almacén

Este documento acompaña a `infra/postgres/v2/datos-prueba-integracion.sql`.
Ejecutar el SQL solamente en la base de integración después de las
migraciones faltantes. Las identidades y las URL dependen del entorno.

## Áreas e identidades

| Módulo | UUID de área | Estado |
|---|---|---|
| Farmacia Central | `00000000-0000-4000-8000-000000005109` | Provisional acordado, cargado por el script como FARMACIA. |
| Urgencias | `a996c0a7-cef4-4540-a59a-653a49bf41fd` | Provisional acordado, cargado como URG. |
| Banco de Sangre | `d522db41-1990-42c5-8553-699910a5db0d` | Provisional propuesto para la prueba, cargado como BS. |
| Piso Hospitalario | `d0f089bf-a9c4-4d96-83b6-87279a7ce151` | Provisional acordado. Alta y vínculo de PH con el código HOS de Seguridad pendientes. |
| Quirófano | `00000000-0000-4000-8000-000000005107` (QX) | La consulta de catálogo no requiere un UUID de área. |

Ninguno de estos UUID se presenta como oficial. Sustituirlos solo tras
acordar la transición con el catálogo oficial. Seguridad proporciona los
usuarios y su `sub` (UUID de identidad). `personalUuid` identifica al
trabajador y es distinto del UUID de área. El script no crea usuarios
autenticables ni permisos en Seguridad. La asociación de identidades con
áreas debe acordarse antes de las pruebas compartidas. Seguimiento y acuse por área usan el claim local `area_id`, que Almacén asigna a cuentas de servicio registradas.

## URL y permisos de API

- `ALMACEN_URL` y `Seguridad__Url` deben configurarse con las direcciones
  accesibles del entorno. Las URL finales todavía no están confirmadas.
- `GET {ALMACEN_URL}/salud` devuelve 200 y `{"estado":"disponible"}`.
  Las demás rutas de esta tabla requieren JWT.
- Seguridad define emisor `hospital-seguridad`, audiencia `hospital-api` y
  firma RS256 validada con JWKS. Seguridad emite roles. Almacén asigna los
  permisos de personas en `Seguridad:PermisosPorRol`.
- En `Seguridad:CuentasServicio:<client_id>`, configurar `Modulo` (claim
  emitido por Seguridad), `ModuloOrigen` si el código de requisición difiere,
  `AreaId`, `SolicitanteId` (UUID interno estable de la cuenta para auditoría)
  y `Permisos`. Las cuentas del ambiente compartido siguen pendientes.
  Para probar con Seguridad local, usar `Seguridad__Url=http://localhost:5089`
  en Development y desactivar `AccesoLocal__Habilitado`.

| Operación | Método y ruta | Permiso actual |
|---|---|---|
| Registrar requisición | POST /api/solicitudes-insumos | almacen.solicitudes.crear |
| Buscar insumos | GET /api/catalogo/insumos?q=gasa | almacen.solicitudes.crear |
| Consultar existencia | GET /api/inventario?unidad={unidad}&almacen=CENTRAL&clave={clave} | almacen.inventario.leer |
| Consultar artículo por clave | GET /api/articulos/{claveArticulo} | almacen.catalogo.leer |
| Seguimiento y comprobante | GET /api/solicitudes-insumos/{folio}/seguimiento y GET /api/solicitudes-insumos/{folio}/comprobantes/{folioSalida} | almacen.solicitudes.seguimiento y ámbito de área |
| Acuse de salida | POST /api/salidas/{folioSalida}/acuse | almacen.solicitudes.recibir y ámbito de área |

## Formatos comprobados de respuesta

| Operación | Forma de respuesta |
|---|---|
| Requisición nueva o repetida | 201 o 200 respectivamente. JSON `{"id":"<uuid>","folio":"<folio>"}`. Para URG, `{"data":{"type":"requisicion","attributes":{"folio":"<folio>"}}}`. Un mismo borrador con datos distintos devuelve 409. |
| Búsqueda de insumos | 200, lista de objetos con `clave`, `nombre` y `unidadBase`. |
| Existencias | 200, lista de saldos por ubicación y lote; sin coincidencias devuelve `[]`. |
| Artículo | 200 con `data.type: "articulo"` y atributos `claveArticulo`, `nombre`, `tipo`, `existencia` y `activo`. Una clave inexistente devuelve 404. |
| Seguimiento | 200 con `folio`, `estado`, `partidas` y `comprobantes`. |
| Comprobante | 200 y archivo JSON. Por partida incluye `partidaSalidaId`, `clave`, `numeroLote`, `fechaCaducidad` y `cantidadSurtida`. |
| Acuse de salida | 200 con `folioSalida`, `recibidoEn`, `aceptada` y `rechazada`. La petición identifica cada partida y exige motivo si hubo rechazo. |

Ver [ejemplos completos de requisición y acuse](integracion-farmacia-quirofano.md).
El acuse de salida registra la recepción de material. Es distinto del acuse
técnico de un evento.

## Entrega de eventos y acuse técnico

El despachador existente envía por POST a la URL del receptor configurado.
Un evento genérico se envía como JSON
`{"id":"<UUID_EVENTO>","tipo":"<TIPO>","version":1,"agregadoId":"<UUID>","correlacion":null,"datos":{}}`.
El encabezado `Idempotency-Key` contiene el mismo UUID del evento. El receptor
debe deduplicar por ese identificador. Almacén espera una respuesta 2xx con
`{"eventoId":"<MISMO_UUID_EVENTO>"}`. Una respuesta 2xx sin ese acuse no
confirma la entrega genérica. Las alertas operativas usan su formato
específico y el despachador acepta su HTTP 2xx como acuse técnico.

Las URL de receptores, los permisos entre servicios y qué eventos enviará
cada módulo se confirman por ambiente. Farmacia consultará por GET.
El contrato de alertas de Urgencias por `/api/alertas-insumos` y su acuse
`204` siguen pendientes de implementación y son un flujo separado.
El script no publica eventos ni inventa acuses para la prueba.