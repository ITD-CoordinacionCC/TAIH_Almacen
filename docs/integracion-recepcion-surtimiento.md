# Integracion de recepcion, inventario y surtimiento

Ramas de origen: `feature/recepcion-inventario-fisico` (`b2e1711`) y
`features/solicitudes-surtimiento-farmacia` (`3ca8ab4`).
La integracion conserva sus servicios y permisos en Program.cs y los contratos
de CU-35. Los datos y volumenes locales existentes no se reinicializan.

## Una entrada por transferencia

CU-07 captura la mercancia fisica por UUID del traslado, revisa su origen documental
y permite clasificar lo recibido mediante CU-06. CU-04 confirma las cantidades
aceptadas. CU-25 conserva su URL y sus DTO de entrada/salida, pero delega en esa
misma confirmacion; ya no inserta directamente existencias ni movimientos.

Recorrido para el receptor:

1. `POST /api/recepciones/transferencias/{transferenciaId}` con folio y cantidades fisicas.
2. `POST /api/recepciones/{recepcionId}/validacion` con aceptadas, rechazadas y retenidas.
3. `POST /api/recepciones/{recepcionId}/origen/revision` con la revision documental.
4. Confirmar por CU-04 **o** por `POST /api/transferencias-internas/{transferenciaId}/recepcion`.

Si se usa CU-25 antes de esos pasos, responde 409 explicando el requisito.
Sus cantidades aceptadas deben coincidir con CU-06. El UUID de traslado se usa
como identificador de operacion cuando CU-25 realiza la primera confirmacion.
Si CU-04 ya confirmo, CU-25 devuelve la conciliacion sin volver a incrementar.
Repetir la misma solicitud conserva el resultado; cambiarla da conflicto.
Los comandos bloquean traslado antes que recepcion para serializar ambos caminos.

La confirmacion actualiza cantidades recibidas, estado RECIBIDA/CONCILIADA y un
evento pendiente de conciliacion en la misma transaccion que el saldo y sus
movimientos. Recibir 18 de 20 deja una diferencia abierta de dos. El evento no
se presenta como una notificacion entregada: faltan publicador y acuerdo externo.

CU-24 guarda `ubicacion.almacen` como origen/destino; los IDs de ubicacion
concretos permanecen en su autorizacion. Evita confundir la clave de un estante
con la clave del almacen. La prueba local sigue limitada a CENTRAL de
UNIDAD-PRUEBA. Las ubicaciones de la misma CENTRAL se mueven por reubicacion,
no por CU-24. No se crearon subalmacenes ni inventario de Farmacia; el esquema
actual solo enumera CENTRAL/FARMACIA y los demas destinos siguen por acordar.

Las recepciones CU-25 historicas sin vinculo CU-07 conservan su comprobante y
sus reintentos, sin generar entradas nuevas. Un traslado ya recibido por ese
camino no puede volver a importarse como una recepcion nueva CU-07.

### CU-25 en una sola peticion

`POST /api/transferencias-internas/{transferenciaId}/recepcion-completa` acepta
`folioRecepcion`, `partidasFisicas` (las mismas de CU-07),
`partidasAceptadas` (las mismas de CU-25) y `revision` (la misma revision
documental de origen). El operador necesita los permisos de recepcion de
transferencias, gestion de recepcion y autorizacion del origen.

Esta ruta es para cantidades efectivamente recibidas e inspeccionadas como
conformes. Puede haber faltantes respecto de lo enviado. Para cantidades
rechazadas, retenidas, con dictamen tecnico, o para una recepcion ya capturada,
usa el flujo por etapas. La captura, validacion, revision y confirmacion
comparten una transaccion. Un reintento identico devuelve el resultado anterior.

## Migracion 017 y lotes retirados

Aplicar `017_integracion_transferencias_retiros.sql` en la primaria despues de
las migraciones 003 a 016. Se instala aparte del esquema v2 original.
Para una base que ya tenga parte de las migraciones, identificar las faltantes;
no repetir 003 ni reinicializar el esquema sobre sus movimientos existentes.

017 normaliza origen/destino historicos solo cuando hay autorizacion con IDs
verificables. Sincroniza metadatos de transferencias CU-07 ya confirmadas sin
repetir entradas, movimientos ni eventos historicos. Si detecta que una
transferencia ya tiene entrada por ambos caminos, aborta la migracion completa
para conciliar; no resta cantidades automaticamente.

Incorpora la proteccion de CU-32 que antes estaba solo como borrador. Un lote
con RETIRO_LOTE_INICIADO no puede aumentar existencias ni generar SALIDA o
TRASPASO_SALIDA, aunque el expediente se haya cerrado. Las bajas siguen siendo
posibles. Los conflictos de inventario se devuelven como 409, no como 500.
Una transferencia con faltantes impide cerrar el retiro hasta conciliarla.
La devolucion fisica de un lote retirado sin reponer disponible sigue requiriendo
el flujo acordado con el equipo; no se habilita por cerrar el expediente.

El archivo `docs/cu-32-bloqueo-retiro-borrador.sql` se conserva como antecedente;
**no ejecutarlo ademas de 017**. El borrador de equivalencias CU-18 sigue fuera
de las migraciones: su API y reglas pendientes estan documentadas por su responsable.
Esta integracion no convierte los casos pendientes del compañero en terminados.

## Migracion 018: bitacora operativa

Aplicar `018_bitacora_operativa.sql` despues de 017, antes de desplegar el
codigo que usa `almacen.registrar_bitacora_operativa`. La funcion registra
solo las combinaciones autorizadas de accion y entidad. Conserva la escritura
de auditoria dentro de la transaccion de negocio. El rol escritor mantiene
revocados INSERT, UPDATE, DELETE y TRUNCATE sobre `almacen.bitacora`.

Las pruebas HTTP de surtimiento también cubren la competencia de dos
solicitudes por el mismo saldo, el despacho por empaque, el comprobante,
el acuse por área, la sustitución autorizada y la baja con disposición.

## CU-17: cerrar el faltante de una partida

Aplicar la migracion 020 despues de 019. En la consulta GET
/api/solicitudes-insumos/{solicitudId}/faltantes, cada partida incluye
partidaId. El responsable con permiso almacen.solicitudes.cerrar-faltante puede
ejecutar POST /api/solicitudes-insumos/{solicitudId}/partidas/{partidaId}/cierre-faltante
con un cuerpo como {"motivo":"El area ya no requiere el material"}.

La operacion cierra todo el remanente autorizado de esa partida, libera sus
reservas activas y conserva las salidas previas. El cierre queda registrado
con responsable y fecha. Si se repite con el mismo motivo, devuelve el cierre
previo. Un motivo diferente devuelve 409. El seguimiento muestra la cantidad
como cancelada y la descuenta del pendiente.

## Verificacion reproducible

Con Docker Compose v2 saludable y las credenciales en el .env local:

```text
python scripts/probar_recepcion_pendientes.py
```

Crea una base temporal independiente, instala v2 y las migraciones 003 a 020, usa escritor en
primaria y lector en replica y elimina solo esa base al terminar. No imprime
contrasenas. Ejecuta las pruebas .NET en secuencia y nueve scripts SQL de regresion. Para revisar problemas de concurrencia entre clases, ejecutar el mismo comando con --paralelo. Conserva las restricciones de bitacora y descarta las instrucciones de conexion fija de las migraciones antes de ejecutarlas en la base temporal.
La actualizacion 017 tambien se prueba sobre una entrada previamente confirmada:
conserva su saldo y movimiento, y rechaza una simulacion de doble entrada historica.

La prueba nueva `RecepcionSurtimientoHttpTests` cubre confirmacion CU-25 primero,
CU-04 primero y ambos simultaneos; bloquea omitir la revision documental; verifica
una entrada de 18, dos faltantes, reimportacion y reintentos con datos distintos;
reserva ocho y surte ocho una sola vez, dejando diez. Comprueba que los lotes
retirados impiden nuevas entradas por HTTP y despachos por SQL incluso tras el
cierre, y que el fallo conserva el saldo.

Se actualizo Microsoft.Bcl.Cryptography a 10.0.16, version corregida indicada en
https://github.com/advisories/GHSA-jhxf-6qff-p2jg. La revision NuGet con dependencias
transitivas no reporta paquetes vulnerables al realizar esta integracion.

Para compartir el entorno, cada compañero actualiza develop, restaura NuGet,
conserva sus secretos locales y aplica solo las migraciones que le falten. El
Compose y los puertos siguen siendo los de README_Almacen_v2.md. No compartir
.env ni eliminar volumenes. Los acuerdos externos pendientes continuan en
`docs/pendientes-base-datos.md`.
