# CU-27 Capturar el conteo fisico

## Registro y consulta

POST /api/inventarios-fisicos/{inventarioId}/capturas recibe un identificador
de captura id, ubicacionId, tipo, articuloId, loteId, equipoId, cantidad,
observacion, incidencia, referencia y resuelveId.

Los tipos son MATERIAL, EQUIPO y ZONA_VACIA. Para material se usa articuloId
y el lote cuando el articulo lo requiere. Para equipo se usa equipoId y una
cantidad de cero o uno; el registro conserva numero de inventario y serie.
Una ubicacion vacia se registra con cantidad cero, sin identificadores de
material. Esto registra cero en las partidas del corte de esa ubicacion.
Las diferencias permanecen por partida; no se suman cantidades de distintas
unidades de medida como una unica diferencia de zona.

El contador requiere almacen.inventario.contar y debe estar asignado a la
sesion de CU-26 o ser su responsable. La zona debe estar incluida en el
alcance y el inventario en EN_CONTEO.

GET en la misma ruta consulta la replica con almacen.inventario.leer.
Muestra capturas, cantidades de corte, diferencias, incidencias, responsables,
identificacion de equipos y zonas pendientes. La replica puede reflejar la
captura con retraso.

## Incidencias y material inesperado

Las incidencias aceptadas son LECTURA_ILEGIBLE, SIN_REFERENCIA e INCOMPLETO.
Requieren una observacion. Un material o equipo sin identificacion local
requiere ademas referencia con la etiqueta o descripcion encontrada.
La cantidad puede quedar pendiente. No se crean articulos, lotes o equipos
automaticamente a partir de esa descripcion.

Una captura registrada de un articulo y lote no presentes en la foto se marca
como inesperada. Si pertenece al alcance original y la identificacion es
completa, la cantidad del corte para esa combinacion es cero. Si el lote es
ilegible o la clave esta fuera del alcance, la cantidad del corte queda sin
determinar. Una clave fuera del alcance se registra como FUERA_ALCANCE y
requiere investigacion posterior.

Para aclarar una incidencia se registra una captura completa nueva indicando
resuelveId con el identificador de la captura pendiente. Se conserva la
incidencia original y se expone el identificador de la captura que la aclara.
La zona sigue pendiente si quedan incidencias sin aclarar, partidas esperadas
sin contar o equipos de la foto sin verificar.

## Consistencia

Repetir el mismo identificador y datos devuelve el mismo resultado.
Cambiar los datos de ese identificador produce conflicto. Una segunda
captura completa de la misma partida o serie en la zona requiere el reconteo
de CU-28. Una misma serie presente no puede contarse como encontrada en dos
ubicaciones del mismo inventario.

Registrar un conteo completo actualiza cantidad_contada en el detalle de
conteo existente. cantidad_sistema conserva la foto de CU-26. Las capturas
inesperadas quedan en su propio registro para investigacion; no alteran la
foto original ni crean saldo operativo. La captura no registra movimientos,
ajustes ni cambios de custodia o estado operativo de equipos.

## Instalacion y prueba

La migracion 012_captura_inventario.sql requiere el esquema v2 y la 011.
Los procedimientos escriben en la primaria y la consulta usa la replica.
La prueba CapturaFisicaHttpTests cubre sesion aun cerrada, permiso y
asignacion del contador, captura simultanea sin duplicados, conflicto al
intentar reemplazar el conteo original, cantidades invalidas, material
sin referencia, aclaracion, sorpresa, serie y zona vacia.
Verifica 30 fisicas, 28 contadas, diferencia -2, saldo operativo 30 y cero
movimientos de inventario. La asignacion real de identidades y permisos
corresponde a Seguridad. La investigacion y el ajuste siguen por CU-28 y CU-29.
