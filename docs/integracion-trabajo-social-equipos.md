# Prestamo de equipo para el egreso social

La disponibilidad posterior al retorno se controla con el [dictamen tecnico de
equipos devueltos](revision-equipos-devueltos.md), disponible desde la migracion 026.

Contrato de la implementacion de Almacen para CU-18 y CU-19 de Trabajo Social.
La API permite solicitar, autorizar con reserva, entregar y devolver piezas.
La indicacion es responsabilidad clinica; Trabajo Social gestiona el apoyo.
Almacen conserva custodia, autorizacion, entrega y devolucion. No valida aptitud
clinica del paciente ni del domicilio y no bloquea el alta medica.

## Preparacion del ambiente

Aplicar el esquema y las migraciones hasta `025_prestamos_equipo.sql` en la
principal antes de arrancar esta version de API. No aplicar solo la semilla.
Para la demostracion, ejecutar como administrador
`infra/postgres/v2/datos-prueba-prestamo-ts.sql` exclusivamente en la base de
integracion/pruebas. Se puede repetir; detecta conflictos y no devuelve,
desbloquea ni repone automaticamente un equipo utilizado.

| Dato provisional | Valor |
| --- | --- |
| Area de Trabajo Social | `00000000-0000-4000-8000-000000005110` |
| Modulo en area_ref | `TS` |
| Clave del articulo | `ALM-EQ-SILLA-TS` |
| Numero de inventario | `INV-TS-PRUEBA-001` |
| Ubicacion de retorno | `INT-PRESTAMO-TS` |

Estos identificadores se sustituyen por los institucionales al integrar.
La silla es ficticia, no un equipo habilitado para uso en pacientes.

La migracion de prestamos se renombro de `024_prestamos_equipo.sql` a
`025_prestamos_equipo.sql` al integrar develop, porque 024 corresponde a
reportes de mantenimiento de Piso. Si la antigua 024 de prestamos ya fue
aplicada (como en la demostracion local), **no ejecutar 025 de nuevo**:
el cambio es de nombre, no de estructuras. Aplicar por separado las
migraciones nuevas pendientes de develop, incluida 024 de mantenimiento,
previo respaldo. Conservar el historial del despliegue indicando que la
antigua 024 de prestamos equivale a 025. No eliminar tablas ni reiniciar
prestamos para corregir la numeracion.

## Identidad y permisos

Todas las rutas exigen Bearer JWT. `sub` identifica al operador con UUID.
El area de la solicitud se obtiene del claim `area_id`, nunca del cuerpo;
debe estar activa en `area_ref` con modulo `TS` al crear.

| Operacion | Permiso |
| --- | --- |
| Crear | `almacen.equipos.solicitar` |
| Consultar solicitudes propias | `almacen.equipos.seguimiento` y `area_id` |
| Consultar todas, personal de Almacen | `almacen.equipos.seguimiento.global` |
| Autorizar/rechazar | `almacen.equipos.autorizar` |
| Entregar | `almacen.equipos.entregar` |
| Recibir devolucion | `almacen.equipos.devolver` |
| Cancelar | `almacen.equipos.cancelar` y ambito propio o seguimiento global |

El solicitante no puede autorizar su propia solicitud. Para los JWT de
`hospital-seguridad`, los permisos y el area provienen de la configuracion
de Almacen, no de permisos arbitrarios en el token. Configurar una cuenta
de servicio dedicada (nombre del ejemplo a sustituir por el client_id real):

```json
{
  "Seguridad": {
    "CuentasServicio": {
      "trabajo-social": {
        "Modulo": "TS",
        "ModuloOrigen": "TS",
        "AreaId": "UUID-DEL-AREA-TS",
        "SolicitanteId": "UUID-DEL-SOLICITANTE-DE-SERVICIO",
        "Permisos": [
          "almacen.equipos.solicitar",
          "almacen.equipos.seguimiento"
        ]
      }
    }
  }
}
```

El token debe contener `rol: SERVICIO`, `sub` y `client_id` coincidentes con
la cuenta configurada y el `modulo` acordado con Seguridad. `Modulo` valida
el valor institucional del token; `ModuloOrigen: TS` identifica el flujo en
Almacen. La API usa `SolicitanteId` como UUID para registrar el actor aun si
el `sub` de la cuenta es texto. No enviar secretos en el cuerpo.
La cuenta TS no obtiene permisos para autorizar, entregar, devolver o leer
otras areas aunque se los agreguen al token o a su lista configurada.
En los roles internos, ALM_SUPERVISOR_ALMACEN autoriza/cancela y
ALM_ALMACENISTA entrega/devuelve; ambos pueden consultar seguimiento global.
La configuracion de Seguridad y sus tokens reales requiere coordinacion con ese equipo.
Los encabezados internos usados en las pruebas no autentican la API real.

## Crear y consultar desde Trabajo Social

`POST {ALMACEN_URL}/api/solicitudes-equipo`

```json
{
  "folioReferencia": "TS-PRUEBA-001",
  "pacienteUuid": "11111111-1111-4111-8111-111111111111",
  "fechaRequerida": "2026-12-20T10:00:00-06:00",
  "indicacionClinica": {
    "personalUuid": "22222222-2222-4222-8222-222222222222",
    "referencia": "INDICACION-FICTICIA-001"
  },
  "receptorPrevisto": {
    "nombre": "Persona ficticia",
    "relacion": "HIJA"
  },
  "partidas": [
    { "claveEquipo": "ALM-EQ-SILLA-TS", "cantidad": 1 }
  ]
}
```

Los UUID del ejemplo son ficticios. En integracion deben pertenecer a
Expediente y al personal clinico respectivamente. La API conserva estas
referencias; no consulta actualmente esos modulos para validarlas.
Se admite una referencia por solicitud, prefijo `TS-`, maximo 100 caracteres;
si un plan tiene varias solicitudes, Trabajo Social debe generar referencias
distintas (por ejemplo, sufijos). Cantidades enteras de 1 a 100, de 1 a 20
claves distintas. Nombre del receptor hasta 200 caracteres, relacion hasta 50;
referencia clinica hasta 200. No enviar diagnosticos ni copia del expediente.
La fecha usa ISO 8601 con zona; puede representar una necesidad atrasada.

Devuelve `201 Created` con seguimiento y encabezado Location, o `200 OK` si
ya existe la misma referencia del area con el mismo contenido. No depende
de que el mismo trabajador social reintente. Las partidas se comparan sin
depender de su orden; los demas datos deben mantenerse iguales. Una referencia
existente con otros datos da `409 Conflict`. No existe edicion del borrador:
cancelar antes de entregar y crear otra referencia cuando corresponda.

`GET {ALMACEN_URL}/api/solicitudes-equipo/{folioSolicitud}`

Creacion y consulta devuelven el mismo contrato (sin envoltura JSON:API):

```json
{
  "solicitudId": "33333333-3333-4333-8333-333333333333",
  "folioSolicitud": "EQ-33333333333343338333333333333333",
  "folioReferencia": "TS-PRUEBA-001",
  "pacienteUuid": "11111111-1111-4111-8111-111111111111",
  "estado": "SOLICITADO",
  "motivo": null,
  "fechaRequerida": "2026-12-20T16:00:00Z",
  "partidas": [
    {
      "claveEquipo": "ALM-EQ-SILLA-TS",
      "solicitada": 1,
      "autorizada": 0,
      "entregada": 0,
      "pendiente": 1,
      "devuelta": 0
    }
  ],
  "equipos": [],
  "reservas": []
}
```

Trabajo Social guarda `folioSolicitud` en su plan junto con `folioReferencia`.
El area del JWT limita la lectura; conocer el folio o pacienteUuid no concede
acceso. Una solicitud ajena responde 404. La consulta usa principal para
reflejar inmediatamente la operacion, sin esperar replicacion.

## Estados y cantidades

| Estado | Significado |
| --- | --- |
| SOLICITADO | Aun sin evaluar |
| AUTORIZADO | Hay cantidades aprobadas y piezas reservadas, sin entrega |
| ENTREGADO_PARCIAL | Se entrego parte de lo solicitado |
| ENTREGADO | Se entrego todo lo solicitado |
| DEVUELTO_PARCIAL | Regreso alguna pieza, pero quedan entregas o devoluciones pendientes |
| DEVUELTO | Se entrego y devolvio todo lo solicitado |
| RECHAZADO | Rechazo con motivo antes de autorizar |
| CANCELADO | Cancelacion con motivo antes de la primera entrega |

No convertir todos estos estados a un booleano. `pendiente` es solicitada
menos entregada, no la cantidad sin devolver. Las cantidades entregadas y
devueltas son acumuladas. Un rechazo o cancelacion conserva las cantidades
historicas aunque ya no proceda surtirlas. `motivo` contiene la ultima decision
o cancelacion; no es una resolucion clinica. Una autorizacion parcial puede
ampliarse hasta lo solicitado, con otra operacion y disponibilidad suficiente.
Solo marcar el apoyo material completo cuando las cantidades requeridas
esten entregadas; el resto del plan social lo decide Trabajo Social.

## Operaciones de Almacen

Todas llevan `operacionId` UUID no vacio, nuevo para cada accion de negocio.
El mismo UUID con el mismo folio, tipo y cuerpo devuelve el resultado original,
incluso si el prestamo ya avanzo; no vuelve a reservar, entregar o devolver.
Reutilizarlo con otro cuerpo o solicitud da 409. Para conocer el estado actual
despues de un reintento antiguo, usar GET.

### Autorizar y reservar

`PATCH /api/solicitudes-equipo/{folioSolicitud}/evaluacion`

```json
{
  "operacionId": "44444444-4444-4444-8444-444444444444",
  "decision": "APROBAR",
  "motivo": "Apoyo autorizado",
  "partidas": [{ "claveEquipo": "ALM-EQ-SILLA-TS", "cantidad": 1 }]
}
```

Incluir todas las partidas con la cantidad total aprobada (puede ser cero en
alguna; al menos una positiva). No disminuir autorizaciones ya emitidas.
Almacen selecciona y reserva piezas disponibles de CENTRAL en una transaccion.
Si no hay suficientes, devuelve 409 sin cambios; autorizar menos o reintentar
cuando haya disponibilidad. `reservas` devuelve `equipoId`, `numeroInventario`
y `claveEquipo`, que se usan para preparar la entrega.
Para rechazar: `decision: "RECHAZAR"`, motivo obligatorio y `partidas: []`.

### Registrar entrega

`POST /api/solicitudes-equipo/{folioSolicitud}/entregas`

```json
{
  "operacionId": "55555555-5555-4555-8555-555555555555",
  "equipos": ["UUID-DE-LA-PIEZA-RESERVADA"],
  "receptorReal": { "nombre": "Persona ficticia", "relacion": "HIJA" },
  "fechaPrevistaDevolucion": "2027-01-20T10:00:00-06:00"
}
```

De 1 a 100 UUID distintos, reservados para esta solicitud y todavia operativos.
La fecha prevista debe ser futura. El operador autenticado registra la entrega
fisica y el receptor real; Trabajo Social no confirma esa entrega en su lugar.
La pieza sale de ubicacion fisica de Almacen y pasa a custodia ASIGNADO con
el area gestora, vinculada al paciente mediante la solicitud.
`equipos` en la respuesta incluye equipoId, numeroInventario, claveEquipo,
entregadoEn, fechaPrevistaDevolucion, devueltoEn y condicionDevolucion.

### Registrar devolucion

`POST /api/solicitudes-equipo/{folioSolicitud}/devoluciones`

```json
{
  "operacionId": "66666666-6666-4666-8666-666666666666",
  "equipos": [{
    "equipoId": "UUID-DE-LA-PIEZA-ENTREGADA",
    "ubicacionId": "UUID-DE-LA-UBICACION-DE-RETORNO",
    "condicion": "BUENA",
    "observacion": "Recibida; pendiente revision"
  }]
}
```

Condiciones: BUENA, DANADA o NO_VERIFICADA. Observacion obligatoria hasta 500
caracteres. La ubicacion debe ser activa, compatible y con capacidad.
Se registra el retorno y se bloquea la pieza para revision **en todos los
casos**; no vuelve automaticamente al catalogo disponible. La liberacion
tecnica por Mantenimiento no forma parte de estas rutas. No desbloquear
mediante la semilla ni mediante un reintento de devolucion.

### Cancelar antes de entregar

`POST /api/solicitudes-equipo/{folioSolicitud}/cancelacion`

```json
{ "operacionId": "77777777-7777-4777-8777-777777777777", "motivo": "Apoyo ya no requerido" }
```

Libera las reservas de esta solicitud. Una solicitud con entregas no se
cancela: registrar las devoluciones y conservar su historial.

## Errores y prueba entre equipos

400 datos invalidos; 401 identidad ausente/invalida; 403 permiso/claim faltante;
404 solicitud inexistente o ajena; 409 conflicto de estado, disponibilidad o
reintento; 422 area no habilitada o clave no correspondiente a equipo activo.
Errores de negocio llevan `{"mensaje":"..."}`; errores de modelo/JSON pueden
usar ProblemDetails de ASP.NET. No tratar un timeout como rechazo: repetir
con la misma referencia/operacion y el mismo cuerpo.

Recorrido: crear desde TS, reintentar sin duplicar, autorizar desde Almacen,
consultar reservas, entregar, consultar desde TS, devolver y consultar DEVUELTO.
Verificar que el catalogo no vuelva a contar la silla hasta la revision.
Para empezar a integrar se necesita publicar esta API, aplicar 025 (o reconocer
la antigua 024 de prestamos ya aplicada) y acordar
URL, area y permisos con Seguridad. La base local existente no se actualiza
por escribir estos archivos. La prueba automatica usa una base temporal y
autenticacion de prueba, no certifica la identidad institucional.

## Verificacion local

La pantalla de Almacen incluye una bandeja de prestamos, detalle, autorizacion,
entregas por numero de inventario y devoluciones con ubicacion seleccionable.
La creacion del apoyo sigue siendo responsabilidad del cliente de Trabajo
Social. Las nuevas consultas no requieren otra migracion:

- `GET /api/solicitudes-equipo?estado=PENDIENTES&q=TS-&pagina=1&tamano=20`:
  devuelve `solicitudes`, `pagina` y `hayMas`. Aplica el mismo ambito por area
  que el detalle; el permiso global permite consultar todas las areas.
  Se busca por folio de Almacen, referencia TS o nombre del area, hasta 100
  caracteres. Pagina de 1 a 100000, tamano de 1 a 100.
- `estado` acepta los estados del contrato, `TODAS`, `PENDIENTES`,
  `EN_PRESTAMO` o `VENCIDOS`. Pendientes excluye rechazados, cancelados y
  devueltos completos. En prestamo exige piezas sin retornar; vencidos exige
  piezas abiertas cuya fecha prevista ya paso. Los parciales se calculan
  con las asignaciones reales, como en la consulta individual.
- `GET /api/solicitudes-equipo/capacidades`: devuelve las acciones permitidas
  al usuario autenticado. La pantalla utiliza esos permisos efectivos para
  mostrar sus acciones; la API sigue autorizando cada operacion.
- `GET /api/solicitudes-equipo/ubicaciones-devolucion`: solo con permiso
  `almacen.equipos.devolver`. Lista ubicaciones activas de CENTRAL por clave,
  descripcion y condicion. La devolucion sigue validando capacidad y perfil
  dentro de la transaccion; aparecer en el selector no garantiza espacio.

El detalle conserva los campos anteriores y agrega `receptorPrevisto`,
`nombre` en cada partida y `receptorReal` en cada pieza entregada. Las
respuestas de reintentos guardadas antes de esta ampliacion pueden no tener
esos campos; usar GET para obtener el detalle actual. La pantalla conserva
la clave de operacion al reintentar el mismo contenido durante la sesion y
consulta el detalle actual despues de guardar. Mantenimiento tiene una
seccion separada; cerrar un reporte no libera el bloqueo de revision de un
equipo devuelto.

Verificado el 11 de diciembre de 2026 con
`python scripts/probar_recepcion_pendientes.py`: 83 pruebas aprobadas,
incluidos cinco escenarios HTTP de prestamos, y nueve scripts SQL de
regresion. Compilacion sin errores ni advertencias. La semilla TS se ejecuto
repetidamente sin duplicados y mantuvo el bloqueo de revision de una pieza
usada. La base temporal se elimino al terminar; no se aplico 024 ni la semilla
a `hsp_almacen` en esta verificacion.

Tras integrar develop se verifico nuevamente el conjunto: 91 pruebas y los
nueve scripts SQL aprobados, con compilacion sin errores ni advertencias.
Las pruebas nuevas comprueban cuenta de servicio TS con sub de texto,
asignacion del solicitante UUID configurado, permisos por rol de Almacen,
el prestamo completo, reportes/resolucion de mantenimiento de Piso y carga
del frontend. Las identidades institucionales se simulan dentro del servidor
de pruebas; sigue pendiente el ensayo con JWT reales y modulos desplegados.
La migracion 025 conserva el SQL de la antigua 024 de prestamos. Esta
verificacion uso otra base temporal, eliminada al terminar, sin modificar
los prestamos ni repetir migraciones en `hsp_almacen`.

Con las bandejas de solicitudes y prestamos se ejecutaron 100 pruebas y los
nueve scripts SQL, todos aprobados. Se agregaron escenarios de paginacion y
aislamiento por area, estados parciales y vencimientos, capacidades por rol
y ubicaciones de retorno sin conceder permisos de administracion de zonas.
La vista previa usa una copia de la base local; los ejemplos de pantalla no
representan pacientes ni equipos habilitados para uso clinico real.
