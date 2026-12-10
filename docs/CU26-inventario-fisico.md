# CU-26 Planificar y abrir un inventario fisico

## Datos y alcance

Almacen define folio, tipo GENERAL, CICLICO o SELECTIVO, fecha programada, responsable,
ubicaciones de CENTRAL y contadores asignados. Articulos permite una lista de claves
por UUID; una lista vacia incluye todos los articulos del alcance. Los identificadores
de responsable y contadores se referencian a Seguridad sin claves foraneas entre bases.

## API y permisos

- POST /api/inventarios-fisicos recibe id, folio, tipo, programadoPara,
  responsableId, ubicaciones, articulos y contadores. Requiere
  almacen.inventario.planificar. Genera PROGRAMADO sin modificar saldos.
- POST /api/inventarios-fisicos/{id}/apertura requiere almacen.inventario.abrir.
  El operador debe ser el responsable o un contador asignado.
- GET /api/inventarios-fisicos/{id} requiere almacen.inventario.leer y consulta
  la replica. Devuelve encabezado, plan, corte, foto y movimientos posteriores.

La planificacion repetida conserva el mismo identificador. Cambiar los datos
bajo ese identificador produce conflicto. Abrir repetidamente conserva la foto
y el corte originales. Los UUID de listas se normalizan para que su orden
no cambie la identidad del plan.

## Corte y movimientos urgentes

La apertura bloquea brevemente las escrituras de existencia, movimiento y equipo
mientras captura el saldo, incluyendo filas de saldo cero, y los equipos presentes.
Guarda la hora precisa del corte y el mayor identificador de movimiento persistido.
El bloqueo abarca las tablas durante la transaccion de apertura; no debe confundirse
con una pausa prolongada de la operacion diaria.

Despues del commit siguen permitidos los movimientos operativos. La consulta
identifica los movimientos del alcance posteriores mediante su identificador,
incluso cuando una transaccion tiene una hora de inicio anterior al corte.
La foto queda fija y el saldo operativo puede cambiar. El inventario pasa a EN_CONTEO.
La replica puede demorar en mostrar la apertura o el movimiento reciente.

Un conteo historico sin plan sigue consultable. Su apertura devuelve conflicto
hasta conciliar el alcance y el corte; no se inventa una fecha historica.

## Dependencias y verificacion

La migracion 011_plan_inventario_fisico.sql agrega el plan sin modificar filas
historicas de conteo. La prueba HTTP verifica roles, alcance CENTRAL, reintentos,
apertura simultanea, foto de 30 y de cero, una entrada posterior de 3 y saldo
operativo final 33 con la foto original intacta.

La captura, las incidencias y las series contadas corresponden a CU-27.
La investigacion y el reconteo independiente corresponden a CU-28.
La autorizacion de diferencias y el cierre corresponden a CU-29.
La asignacion real de permisos e identidades sigue dependiendo de Seguridad.
