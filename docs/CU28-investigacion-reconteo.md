# CU-28 Investigar diferencias y registrar reconteo

## Flujo local de Almacen

POST /api/investigaciones-conteo recibe id, capturaId, contadorId y motivo.
El responsable del inventario ordena una investigacion de una captura con
diferencia, incidencia o material inesperado. El segundo contador se asigna
explicitamente y debe ser distinto del autor de la captura original.

POST /api/investigaciones-conteo/{id}/reconteo recibe cantidad, evidencia y
observacion. Solo el segundo contador asignado puede registrar el resultado.
Se conservan la captura original y el reconteo en tablas independientes.
Repetir la misma orden o reconteo devuelve el mismo identificador. Cambiar
su contenido produce conflicto. Otro reconteo requiere otra orden, conservando
todos los resultados de la investigacion anterior.

El reconteo guarda la cantidad fisica observada, su hora, un marcador de
movimientos y una copia de los movimientos del articulo/lote/ubicacion
posteriores al corte de CU-26. Suma entradas y resta salidas para obtener el
saldo conciliado en ese momento. Guarda tambien el saldo operativo observado.

POST /api/investigaciones-conteo/{id}/resolucion recibe causa, propuesta,
evidencia y autoridad cuando corresponde. Si el reconteo coincide con el saldo
conciliado y el operativo y el origen esta identificado, queda CONCILIADA.
Si persiste una diferencia, falta identificar el origen o se investigan equipos
sin movimientos de consumibles conciliables, debe indicarse una autoridad y
queda ESCALADA. Se registra un evento local pendiente de publicacion.
La autoridad es un destinatario explicito del expediente; su identidad y el
canal de entrega deben acordarse con el equipo. Registrar la propuesta no
autoriza ni contabiliza el ajuste de CU-29.

GET /api/investigaciones-conteo/{id} consulta desde la replica la orden, la
captura original, el reconteo, los movimientos conciliados y la resolucion.
Una investigacion escalada conserva esa condicion mientras interviene la
autoridad. Una nueva orden no elimina ni sustituye las anteriores.

## Permisos y datos

Ordenar y resolver requieren almacen.inventario.investigar y la identidad
del responsable del conteo. Recontar requiere almacen.inventario.contar y
la identidad del segundo contador asignado. Consultar usa
almacen.inventario.leer. Seguridad aporta las identidades y la asignacion
real de estos permisos.

La migracion 013_investigacion_conteo.sql requiere el esquema v2 y 011-012.
Las ordenes, reconteos y resoluciones se registran en la primaria. Las tablas
nuevas tienen lectura para escritor y lector; sus cambios se realizan mediante
el procedimiento de CU-28. La captura original y cantidad_contada de CU-27
se conservan. No hay movimientos de ajuste ni cambios de existencias.

## Pruebas

La prueba HTTP usa corte 30, captura original 28, entrada posterior 3 y
reconteo independiente 29. Conserva la diferencia original -2 y registra
diferencia conciliada -4, con saldo operativo 33. Verifica permiso, identidad
distinta, reintentos, evidencia, autoridad obligatoria, evento unico y lectura
desde la replica. Otra orden con resultado 33 se concilia conservando todos
los registros anteriores. El material sin origen exige escalamiento.
La autorizacion y aplicacion de ajustes se verificaran en CU-29.
