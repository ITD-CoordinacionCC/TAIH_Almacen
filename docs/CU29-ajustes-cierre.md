# CU-29 Autorizar ajustes y cerrar el inventario

## Autorizacion y cierre

POST /api/inventarios-fisicos/{inventarioId}/cierre requiere
almacen.inventario.autorizar y una identidad valida. Para separar las funciones
de conteo y autorizacion, el autorizador debe ser distinto del contador
original y del segundo contador del resultado aprobado. Seguridad debe asignar
el permiso a los autorizadores del equipo.

El cuerpo contiene operacionId UUID, evidencia del dictamen de autorizacion,
destinatario de resultados y partidas. Cada partida contiene capturaId,
detalleId si corresponde a la foto de un consumible, equipoId si corresponde
a una serie, investigacionId cuando procede, saldoEsperado, cantidadAprobada,
justificacion y evidencia.

La aprobacion debe cubrir todas las partidas de la foto y las capturas
completas, incluidos materiales inesperados identificados y zonas vacias.
Una zona declarada vacia con varias partidas requiere una linea por detalle;
sus cantidades aprobadas son cero. Si la zona no contiene partidas ni equipos,
se registra una linea de cero asociada a la captura de zona vacia.

La cantidad aprobada debe coincidir con la captura elegida o con el ultimo
reconteo seleccionado. Una diferencia, un material inesperado o movimientos
posteriores al corte requieren investigacion y reconteo documentados.
Una captura inicialmente sin diferencia tambien puede investigarse cuando
existen movimientos posteriores, para conservar una referencia fiable.

## Revalidacion en la primaria

El cierre serializa las escrituras durante la transaccion. Revalida las
capturas, sus investigaciones, las cantidades y los movimientos. Si hubo
movimientos posteriores al reconteo, se mantiene abierto el expediente para
volver a conciliar. Tambien verifica que saldoEsperado coincida con la
existencia actual y que esta corresponda al corte mas los movimientos registrados.

Los saldos reservados o retenidos conservan los controles existentes. Un
ajuste negativo no puede reducir existencias por debajo de esos bloqueos.
Los materiales sin referencia o fuera del alcance y las capturas pendientes
dejan el cierre en conflicto hasta su investigacion e identificacion.

Los equipos se verifican por serie y ubicacion. Una diferencia de custodia o
ubicacion requiere regularizarse mediante el flujo de equipos antes de cerrar;
este cierre no convierte equipos en unidades de existencia de consumibles.

## Resultado atomico

En una sola transaccion se guardan autorizacion, partidas, ajustes, movimientos,
estado CERRADO, acta JSON y evento de resultados en outbox_evento.
Un saldo conciliado de 30 y resultado aprobado de 28 genera
AJUSTE_NEGATIVO de 2, con referencia_tipo CONTEO y referencia_id del inventario.
El saldo queda en 28 y el conteo original se conserva.

La misma operacion con los mismos datos devuelve el resultado original.
Cambiar su contenido o intentar otro cierre para el mismo inventario produce
conflicto. Un fallo en cualquier partida revierte todos los ajustes y deja
abierto el expediente.

GET /api/inventarios-fisicos/{inventarioId}/cierre usa la replica y requiere
almacen.inventario.leer. Devuelve el acta persistida con folio, corte,
autorizador, cantidades, referencias a movimientos y documentos.
Las investigaciones conservan su estado historico y quedan vinculadas al
cierre mediante cierre_operacion_id. El evento identifica el destinatario
indicado; su entrega y acuse externos requieren el canal acordado con el equipo.

## Instalacion y pruebas

La migracion 014_cierre_inventario.sql requiere v2 y 011 a 013. Agrega tablas
locales, la referencia de cierre de las investigaciones y soporte al reconteo
de una captura sin diferencia cruda pero con movimientos posteriores.
El SQL v2 original se conserva.

CierreInventarioHttpTests verifica separacion de permisos, evidencia,
investigacion previa, rollback despues de ajustar la primera partida,
30 a 28 con movimiento negativo de 2, cierre simultaneo idempotente,
reintentos con datos distintos, acta en replica, saldo cambiado despues del
reconteo, bloqueo por cuarentena e incidencias pendientes.
El script prueba_cierre_inventario.sql cubre un sobrante identificado,
una zona vacia con faltante y una serie conforme en el mismo cierre.
