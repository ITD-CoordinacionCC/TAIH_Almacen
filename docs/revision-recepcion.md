# Revision del bloque de recepcion CU-03 a CU-07

Comparacion del documento aprobado `Casos_de_uso_Almacen.docx` con el codigo actual.
La ficha define los requisitos; esta revision distingue lo implementado de lo pendiente.
No se modifican el esquema v2 ni las migraciones en esta revision.

| Caso | Implementado | Pendiente para cerrar la ficha |
| --- | --- | --- |
| CU-03 Monitorear entregas previstas | Registro por referencia, reintento sin duplicar, conflicto al cambiar los datos, fecha prevista, cantidades confirmadas y pendientes por articulo desde la replica. | El estado de excepcion y su resolucion cuando el origen no se aclara no existen en el contrato ni en los estados del esquema. La API actual rechaza o devuelve conflicto; no conserva un expediente de excepcion. |
| CU-04 Recibir y confirmar | Captura de proveedor/documento, partidas, condicion, lote/caducidad; validacion y dictamen antes de confirmar; saldo y movimientos atomicos; reintentos y concurrencia sin duplicar. Consulta del comprobante confirmado desde la replica. | La recepcion de bienes por numero de serie no esta conectada con `equipo_hospitalario`. No hay canal configurado para comunicar entradas a otros modulos. Revisar con el equipo si el comprobante JSON con el folio de recepcion satisface el formato requerido. |
| CU-05 Aceptacion tecnica | Dictamen por partida con resultado, observacion, evidencia como referencia de texto, responsable y fecha. Una partida aceptada sin evidencia o pendiente de dictamen no puede confirmarse. | No hay carga/almacenamiento de documentos ni integracion con el area tecnica. El endpoint registra el dictamen con el permiso general de recepcion; acordar si se necesita otro permiso y la identidad del validador externo. |
| CU-06 Validar recepcion | Clasifica aceptado, retenido y rechazado; exige que sumen lo recibido y documenta motivo y disposicion de las diferencias. Expone la clasificacion y el dictamen para consulta. | No hay envio ni acuse de notificaciones al responsable de resolver diferencias. Falta definir el destinatario, canal y mecanismo de entrega. La evidencia general de diferencias no tiene un campo propio; no confundirla con la evidencia del dictamen tecnico. |
| CU-07 Donacion, canje o transferencia | El esquema permite esos tipos de origen y la confirmacion existente puede procesar recepciones preparadas con esos tipos. | La captura publica solo registra proveedor. Falta vincular la recepcion a un origen autorizado y, en transferencias, a un identificador externo unico y a origen/destino. No hay flujo probado que impida acreditar dos capturas distintas de una misma transferencia. El caso sigue pendiente. |

## Comprobante de CU-04

`GET /api/recepciones/{id}/comprobante` usa MediatR y la conexion de lectura a la
replica. Requiere el permiso `almacen.recepcion.gestionar` y una identidad de usuario
valida, igual que la consulta de validacion.

Devuelve folio de recepcion, identificador de operacion, fecha y responsable de
confirmacion, y los movimientos con articulo, lote, ubicacion, cantidad aceptada y
saldo resultante. Los datos provienen de la confirmacion y de los movimientos
persistidos en la misma transaccion de CU-04. No crea una segunda entrada ni un
folio independiente. Solo aparecen partidas que incrementaron existencias.

Una recepcion inexistente, no confirmada o cuya transaccion fallo devuelve 404.
Como se consulta la replica, tambien puede devolver 404 brevemente mientras llega
la confirmacion. El cliente puede reintentar la consulta. El comprobante es JSON;
no se genera un PDF ni se guarda un documento firmado.

## Dependencias que requieren acuerdo antes de cambiar el esquema compartido

- CU-03: estado y datos del expediente de excepcion, responsable y resolucion.
- CU-04: relacion de las partidas con los bienes individuales y sus series; definir
  el comprobante formal si necesita numeracion o firma propias.
- CU-06: evidencia de diferencias y registro de notificaciones si se exige entrega
  fiable, reintentos y acuses. Definir destinatarios con los otros modulos.
- CU-07: documento/autorizacion del origen, enlace entre recepcion y transferencia,
  identificador externo unico y comparacion del contenido en reimportaciones.
  No usar solamente un folio generado por el cliente para deduplicar transferencias.

La migracion 003 sigue siendo un requisito de los flujos existentes. No se aplica
a bases con datos durante esta revision: debe revisarse antes con el equipo.

## Verificacion

La prueba HTTP de recepcion cubre 100 recibidas, 95 aceptadas y 5 rechazadas, con
saldo inicial de 10 y final de 105. Comprueba el movimiento de 95, la confirmacion
concurrente, los conflictos de reintentos, la reversion al fallar una partida y el
bloqueo por dictamen tecnico. Ahora verifica tambien el comprobante desde la replica,
su autorizacion, la conservacion del mismo folio/movimiento al repetir y la ausencia
de comprobante cuando falla la confirmacion.

Estas comprobaciones no cierran los pendientes de la ficha ni cubren CU-07.
