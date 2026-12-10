# Revision del bloque de recepcion CU-03 a CU-07

Comparacion del documento aprobado `Casos_de_uso_Almacen.docx` con el codigo actual.
La ficha define los requisitos; esta revision distingue lo implementado de lo pendiente.
Actualizacion: los pendientes locales de CU-03 y CU-07 se resuelven con las
migraciones 015 y 016. Ver [recorrido actualizado](CU03-CU07-excepciones-origenes.md).

| Caso | Implementado | Pendiente para cerrar la ficha |
| --- | --- | --- |
| CU-03 Monitorear entregas previstas | Registro por referencia, reintento sin duplicar, conflicto al cambiar los datos, fecha prevista, cantidades confirmadas y pendientes por articulo desde la replica. | Expediente de excepcion, seguimiento y aclaracion con evidencia implementados por 016; bloquea confirmar hasta aclarar. Pendiente solo el intercambio automatico de pedidos/documentos con el modulo emisor. |
| CU-04 Recibir y confirmar | Captura de proveedor/documento, partidas, condicion, lote/caducidad; validacion y dictamen antes de confirmar; saldo y movimientos atomicos; reintentos y concurrencia sin duplicar. Consulta del comprobante confirmado desde la replica. | La recepcion de bienes por numero de serie no esta conectada con `equipo_hospitalario`. No hay canal configurado para comunicar entradas a otros modulos. Revisar con el equipo si el comprobante JSON con el folio de recepcion satisface el formato requerido. |
| CU-05 Aceptacion tecnica | Dictamen por partida con resultado, observacion, evidencia como referencia de texto, responsable y fecha. Una partida aceptada sin evidencia o pendiente de dictamen no puede confirmarse. | No hay carga/almacenamiento de documentos ni integracion con el area tecnica. El endpoint registra el dictamen con el permiso general de recepcion; acordar si se necesita otro permiso y la identidad del validador externo. |
| CU-06 Validar recepcion | Clasifica aceptado, retenido y rechazado; exige que sumen lo recibido y documenta motivo y disposicion de las diferencias. Expone la clasificacion y el dictamen para consulta. | No hay envio ni acuse de notificaciones al responsable de resolver diferencias. Falta definir el destinatario, canal y mecanismo de entrega. La evidencia general de diferencias no tiene un campo propio; no confundirla con la evidencia del dictamen tecnico. |
| CU-07 Donacion, canje o transferencia | Importacion local de transferencias DESPACHADAS con destino CENTRAL. El UUID del traslado vincula una unica recepcion incluso al reintentar. | Donacion, canje vinculado a CU-13 y revision documental local implementados por 015. Persiste notificacion pendiente en outbox. Pendientes intercambio externo, envio y acuse de notificaciones y almacenamiento de archivos. |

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

- CU-03: intercambio automatico con el emisor. El expediente y su aclaracion local ya estan implementados en 016.
- CU-04: relacion de las partidas con los bienes individuales y sus series; definir
  el comprobante formal si necesita numeracion o firma propias.
- CU-06: evidencia de diferencias y registro de notificaciones si se exige entrega
  fiable, reintentos y acuses. Definir destinatarios con los otros modulos.
- CU-07: acordar el intercambio externo de documentos y el canal de notificacion.
  El origen documental, UUID de transferencia, deduplicacion y revision local ya estan implementados en 015.

La migracion 003 sigue siendo un requisito de los flujos existentes. Las 015 y
016 son aditivas; se probaron sobre una base temporal. No se migro hsp_almacen
ni se modificaron sus datos o volumenes.

## Verificacion

La prueba HTTP de recepcion cubre 100 recibidas, 95 aceptadas y 5 rechazadas, con
saldo inicial de 10 y final de 105. Comprueba el movimiento de 95, la confirmacion
concurrente, los conflictos de reintentos, la reversion al fallar una partida y el
bloqueo por dictamen tecnico. Ahora verifica tambien el comprobante desde la replica,
su autorizacion, la conservacion del mismo folio/movimiento al repetir y la ausencia
de comprobante cuando falla la confirmacion.

## Importacion de transferencias en CU-07

La API recibe POST /api/recepciones/transferencias/{transferenciaId}. El cuerpo incluye folioRecepcion y partidas con detalleId, recibida, ubicacionId, condicion y requiereAceptacionTecnica. El origen, articulo, lote y cantidad enviada se leen del traslado registrado. El destino CENTRAL y el estado DESPACHADA delimitan esta prueba. Con la migracion 005 se admite una cantidad fisica entre cero y la enviada. Se conserva la cantidad esperada por partida para calcular el faltante. Una sobreentrega devuelve conflicto. CU-06 clasifica solo lo recibido. La inspeccion de unidades danadas se registra mediante CU-06.

La respuesta contiene recepcionId. La consulta de validacion devuelve los identificadores de partidas necesarios para clasificar y confirmar. La importacion no aumenta existencias. Una repeticion con los mismos datos devuelve el mismo identificador, incluso despues de confirmar. Un cambio de folio o partidas devuelve conflicto. La prueba SQL infra/postgres/v2/prueba_importacion_transferencia.sql comprueba un traslado de 100 piezas enviadas, 95 recibidas y aceptadas, 5 faltantes y un solo movimiento.

Con 015, las transferencias importadas requieren revision documental del origen
antes de confirmar. No cambia el contrato de importacion ni se duplica el recibo.
