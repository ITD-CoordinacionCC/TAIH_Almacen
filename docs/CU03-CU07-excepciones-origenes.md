# CU-03 y CU-07: referencias y origen documental

Alcance local: Almacen Central de `UNIDAD-PRUEBA`, destino `CENTRAL`.
Almacen conserva sus pedidos, recepciones, validaciones, movimientos y saldos.
Los documentos externos se cotejan y capturan localmente. No se escribe en la
base de Farmacia, Abasto ni Seguridad, ni se da por acordada una API externa.

## Instalacion

Sobre v2 con las migraciones 003 a 014 ya instaladas, aplicar en la **primaria**,
en orden, `015_origenes_recepcion.sql` y `016_excepciones_entrega.sql` de
`TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/`.
Si incorpora tambien la rama de surtimiento, aplicar despues 017 conforme a
la [guia de integracion](integracion-recepcion-surtimiento.md).
No volver a ejecutar el esquema inicial ni la migracion 003 sobre las recepciones
existentes. Los scripts son migraciones de una sola aplicacion, con transaccion.
No eliminan recepciones, movimientos ni existencias historicas.

En Windows se puede enviar cada archivo a psql sin exponer contrasenas:

```powershell
Get-Content -Raw TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/015_origenes_recepcion.sql | docker compose -f compose.almacen-v2.yaml exec -T principal psql -X -v ON_ERROR_STOP=1 -U almacen_admin -d BASE_A_MIGRAR
Get-Content -Raw TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/016_excepciones_entrega.sql | docker compose -f compose.almacen-v2.yaml exec -T principal psql -X -v ON_ERROR_STOP=1 -U almacen_admin -d BASE_A_MIGRAR
```

Revisar y sustituir `BASE_A_MIGRAR` antes de ejecutar. En esta entrega se probaron
ambas migraciones en una base temporal con primaria y replica. No se aplicaron
a `hsp_almacen`. El Compose inicial carga el esquema base; las migraciones de
los casos de uso se instalan aparte. Los volumenes y el SQL v2 siguen intactos.

Las tablas nuevas permiten SELECT al lector y al escritor; sus cambios se
hacen mediante funciones transaccionales. Las consultas pasan por MediatR a
`AlmacenLectura`; los comandos usan `AlmacenEscritura`. Un 404 o estado anterior
puede ser temporal mientras la replica recibe la escritura.

## CU-03: expediente de excepcion

El POST existente `/api/entregas-previstas` conserva sus respuestas 201/200 y su
folio unico por referencia. Un reintento equivalente devuelve el folio original.
El orden de las partidas y las representaciones equivalentes de la fecha no
convierten un reintento en conflicto.

Si esa referencia llega con datos diferentes, responde 409 con `mensaje` y
`excepcionId`, guarda el contenido recibido y no modifica el pedido original.
Repetir el mismo conflicto abierto devuelve el mismo expediente. Un proveedor
inexistente o inactivo genera `ORIGEN_NO_ACLARADO`, sin crear un pedido invalido.
Estas incidencias automaticas tienen `registrada_por=null`: son detecciones del
sistema, no una identidad humana inventada.

Para documentar una referencia aun inexistente:

```json
{
  "id": "UUID-NUEVO",
  "referencia": "REMISION-SIN-PEDIDO",
  "tipo": "REFERENCIA_INEXISTENTE",
  "motivo": "No se encontro el pedido al cotejar la remision",
  "datos": { "documento": "REM-EXTERNA", "origen": "Proveedor emisor" }
}
```

Enviar a `POST /api/entregas-previstas/excepciones`. Los tipos admitidos son
`REFERENCIA_INEXISTENTE`, `REFERENCIA_DUPLICADA` y `ORIGEN_NO_ACLARADO`.
Mismo identificador y contenido devuelve el expediente original; cambiar el
contenido de ese identificador da 409, incluso despues de aclararlo.

`GET /api/entregas-previstas/{referencia}/seguimiento` devuelve el identificador
del pedido si existe, fecha prevista y expedientes con estado, contenido,
responsable, fechas y aclaracion. Su estado es `EN_EXCEPCION` mientras haya alguna
incidencia abierta. La consulta original `GET /api/entregas-previstas/{referencia}`
mantiene su contrato, cantidades y estados originales; no se agregan valores al
enum del esquema. Para una referencia inexistente sigue devolviendo 404.

Para aclarar, enviar a
`POST /api/entregas-previstas/excepciones/{excepcionId}/aclaracion`:

```json
{
  "referenciaCorrecta": "PEDIDO-REGISTRADO",
  "motivo": "Se cotejo el pedido y la referencia correcta es esta",
  "evidencia": "Referencia del documento verificado"
}
```

La referencia correcta debe existir. No se crea ni se modifica un pedido mediante
una aclaracion. Se conserva la referencia erronea y se enlaza el pedido correcto.
Para sustituir un pedido equivocado, registrar el correcto con su propia
referencia y aclarar el expediente contra ese pedido. Repetir la misma aclaracion
devuelve el resultado; intentar cambiarla produce conflicto. Una referencia sin
pedido pero ya aclarada aparece como `ACLARADA` en seguimiento.

Se requiere `almacen.recepcion.gestionar`. El alta manual de una excepcion y su
aclaracion exigen ademas un identificador UUID de usuario autenticado. El permiso
y la identidad deben ser proporcionados por Seguridad cuando se integre.

Una recepcion vinculada con un pedido en excepcion puede capturarse e inspeccionarse,
pero no confirmarse hasta aclarar todas sus incidencias. El bloqueo se verifica
en la misma transaccion que los movimientos y el saldo. La aclaracion no acepta
automaticamente las piezas: siguen aplicando CU-05 y CU-06.

## CU-07: donacion, canje y transferencia

`POST /api/recepciones/origenes` captura `id`, `tipo` (`DONACION` o `CANJE`),
`emisor`, `referenciaExterna`, `folio`, `proveedorId` opcional,
`tramiteCanjeId` obligatorio solo para CANJE, y `partidas` con los mismos datos
fisicos de una recepcion: articuloId, lote, caducidad, recibida, condicion,
ubicacionDestinoId, observaciones y requiereAceptacionTecnica.
Una donacion puede carecer de proveedor registrado; el donante queda identificado
por emisor y referencia. El canje debe corresponder a una salida CU-13 y al mismo
proveedor. La captura conserva la mercancia fisica pendiente sin aumentar saldo.

La combinacion tipo/emisor/referencia externa identifica una unica recepcion.
Repetir el contenido devuelve el identificador original, aunque el cliente envie
otro UUID de recepcion. Cambiar el contenido da 409. El responsable autenticado
forma parte de la solicitud conservada. Conservar exactamente los datos y el
orden de las partidas al reintentar esta captura.

Las transferencias siguen entrando por
`POST /api/recepciones/transferencias/{transferenciaId}`. Se requiere un traslado
local DESPACHADO, origen identificado y destino CENTRAL. Se conservan origen,
destino, UUID del traslado, cantidades esperadas y recibidas. No se depende de
un endpoint externo propuesto ni se inventa un traslado de Farmacia.

Antes de confirmar cualquiera de las nuevas entradas CU-07, usar
`POST /api/recepciones/{recepcionId}/origen/revision`:

```json
{
  "aprobar": true,
  "documento": "ACTA-DONACION-001",
  "fecha": "2026-12-09",
  "emisor": "Responsable emisor del documento",
  "evidencia": "Referencia al acta cotejada",
  "restricciones": "Uso y restricciones revisados; sin condiciones pendientes",
  "restriccionesVerificadas": true
}
```

Se requiere `almacen.recepcion.gestionar` y, para revisar, tambien
`almacen.recepcion.origenes.autorizar`. Se registra usuario autenticado, documento,
emisor, evidencia, fecha y restricciones. Configurar previamente la politica de
caducidad y su zona horaria usada para la fecha operativa. No se admite documento
futuro. Autorizar exige restricciones verificadas; rechazar deja el origen
RECHAZADO y bloquea el ingreso. La revision es inmutable: la misma puede
reintentarse, otra revision devuelve conflicto. PENDIENTE o RECHAZADO no
incrementan saldo aunque CU-06 ya haya clasificado cantidades.

`GET /api/recepciones/{recepcionId}/origen` lee de replica el expediente, revision,
folio, partidas y si esta confirmado. CU-06 clasifica solo lo fisicamente recibido.
Un faltante de traslado se conserva aparte de sus cantidades rechazadas.

Donacion o transferencia autorizada: confirmar por CU-04. Canje autorizado:
confirmar por `/api/tramites-caducidad/{tramiteId}/reposiciones`, vinculando
recepcion y operacion. Se revalida el mismo articulo, vigencia, proveedor y limite
del canje, y se registran vinculo, movimientos y saldo atomicamente. Confirmar
ese canje por el endpoint generico devuelve 409. Los contratos de CU-35 no cambian.

Las recepciones historicas no se convierten en autorizadas mediante una inferencia
ni se alteran sus movimientos. Si se reimporta una transferencia historica aun
sin expediente de origen, se conserva el mismo recibo y se documenta su origen;
no se vuelve a incrementar el saldo.

## Verificacion y pendientes externos

Archivos de esta ampliacion, ademas de esta guia:

- Migraciones `015_origenes_recepcion.sql` y `016_excepciones_entrega.sql`.
- Controllers `OrigenesRecepcionController.cs`, `ExcepcionesEntregaController.cs`
  y respuesta de conflicto de `EntregasPrevistasController.cs`; registro DI en `Program.cs`.
- Comandos/handlers `OrigenesRecepcion.cs`, `ExcepcionesEntrega.cs` y resultado
  extendido en `RegistrarEntregaPrevista.cs`.
- Infraestructura `OrigenesRecepcion.cs`, `ExcepcionesEntrega.cs` y
  `Escritura/EscrituraEntregasPrevistas.cs`.
- Pruebas nuevas `OrigenRecepcionHttpTests.cs`, `ExcepcionesEntregaHttpTests.cs`;
  ajustes de `TransferenciaHttpTests.cs` y `EntregasPrevistasReplicaTests.cs`.
- `infra/postgres/v2/prueba_importacion_transferencia.sql`,
  `scripts/probar_recepcion_pendientes.py`, `README_Almacen_v2.md` y
  `docs/revision-recepcion.md`.

Para repetir la regresion con Docker v2 ya saludable, desde la raiz del proyecto:

```text
python scripts/probar_recepcion_pendientes.py
```

Requiere Python y el SDK de .NET del proyecto. Compila las pruebas, crea una base
temporal, instala v2 y las migraciones, ejecuta las pruebas y elimina solo esa
base al terminar, incluso si una prueba falla. Lee las credenciales de Compose
en memoria y no las imprime. Nunca elimina volumenes ni reinicializa hsp_almacen.

`OrigenRecepcionHttpTests` cubre captura, deduplicacion, conflictos, permiso de
revision, restricciones sin verificar, bloqueo sin documento, 100 recibidas con
95 aceptadas y 5 rechazadas, lectura desde replica, canje vinculado y saldo unico.
`ExcepcionesEntregaHttpTests` verifica referencia inexistente, duplicada y origen
desconocido, aclaracion con evidencia, idempotencia, bloqueo de confirmacion,
pedido original de 100, movimiento y saldo de 95 una vez y cinco pendientes.
La prueba de CU-03 existente aclara su conflicto antes de confirmar. La de
transferencias ahora registra y revisa el documento de origen antes de ingresar.

Tras integrar surtimiento: 34 pruebas .NET y ocho scripts SQL aprobados en
una base temporal aislada, sin omisiones. Se eliminaron solo los datos de esa base temporal.
La solucion compila con cero errores usando una salida separada
de las APIs ya abiertas. La advertencia NU1903 detectada para `Microsoft.Bcl.Cryptography` 10.0.2 se
corrigio posteriormente en la integracion con surtimiento, usando 10.0.16.
Ver la [guia de integracion](integracion-recepcion-surtimiento.md).
Las pruebas usan una identidad de prueba automatizada;
no requieren que el usuario consiga un JWT manualmente.

Queda pendiente acordar con los equipos el intercambio/importacion automatica de
pedidos, documentos y autorizaciones; la carga de archivos y firma del documento
no estan implementadas. Las notificaciones de origen pendiente y de diferencias
se persisten en `outbox_evento`, identificando al receptor como responsable local.
Revalidar las mismas diferencias no duplica el aviso. Su envio,
destinatario externo y acuse requieren un canal e identidades acordados; no se
presenta como una notificacion entregada. Estos acuerdos no bloquean el recorrido
local documental probado, pero si la integracion entre modulos.
