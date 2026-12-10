# CU-13 Gestionar redistribucion y canje por caducidad

## Alcance e integracion

Almacen administra el tramite, su evidencia documental y los movimientos de CENTRAL.
La aceptacion externa se captura con emisor, fecha, folio y referencia de evidencia.
El usuario autenticado que la registra queda identificado en la decision.
La conexion automatica con Abasto debe acordarse con su equipo. Esta captura documenta
una autorizacion ya obtenida; no consulta ni crea aprobaciones en otros modulos.
Seguridad debe asignar los permisos almacen.caducidad.tramitar y
almacen.caducidad.autorizar al personal autorizado.

## Recorrido en Swagger

1. GET /api/tramites-caducidad/candidatos consulta en la replica los saldos de
   CENTRAL proximos a caducar o vencidos segun la politica de CU-11.
2. POST /api/tramites-caducidad recibe id UUID, tipo CANJE o REDISTRIBUCION,
   existenciaId, cantidad, destino, proveedorId y folioSalida de hasta 20 caracteres.
   El mismo id con los mismos datos devuelve el mismo tramite.
3. POST /api/tramites-caducidad/{id}/decision requiere el permiso de autorizacion.
   Incluye aprobar, emisor, fecha del documento, referencia y evidencia.
   Una decision negativa conserva el material en su estado y registra el rechazo.
4. POST /api/tramites-caducidad/{id}/salida revalida saldo y autorizacion en la
   primaria y registra encabezado, detalle, descuento, movimiento y evento juntos.
   El reintento devuelve la misma salida. Las redistribuciones requieren lote vigente.
5. Para CANJE, capturar e inspeccionar una recepcion nueva mediante CU-04 y CU-06.
   Antes de confirmarla llamar POST /api/tramites-caducidad/{id}/reposiciones con
   recepcionId y operacionId. Esta operacion invoca la confirmacion existente de CU-04
   en la misma transaccion que vincula el canje. Debe coincidir el proveedor, el
   articulo y la cantidad pendiente. El lote de reposicion debe estar vigente y
   ubicado en CENTRAL. Se admiten reposiciones parciales con distintas recepciones.
6. Para REDISTRIBUCION, POST /api/tramites-caducidad/{id}/acuse captura aceptada,
   folio y evidencia del destino. Rechazar despues de despachar registra el rechazo.
   La devolucion fisica debe recibirse por el caso de devoluciones correspondiente;
   el acuse por si solo no acredita piezas de vuelta ni modifica el inventario externo.
7. GET /api/tramites-caducidad/{id} consulta en la replica la decision, la salida,
   los movimientos y las recepciones de reposicion vinculadas.

## Reglas y limites

- El tramite conserva sus estados y documentos al repetir solicitudes identicas.
  Cambiar la decision, el contenido o el responsable en un reintento da conflicto.
- La creacion requiere fecha operativa y politica de proximidad configuradas.
- Crear o autorizar un tramite no inmoviliza piezas; la salida revalida la disponibilidad.
- Un saldo reservado o retenido requiere conciliacion o resolucion documentada
  de Calidad antes de su entrega. CU-13 no cancela reservas ni libera cuarentenas.
- La excepcion al bloqueo por caducidad solo permite la devolucion documentada
  de CANJE que genera el procedimiento de CU-13. El surtimiento ordinario de
  vencidos sigue rechazado. El material original vencido nunca se vuelve surtible.
- La reposicion crea una entrada nueva mediante CU-04. Conserva su lote y folio
  de recepcion y no modifica la caducidad ni el movimiento original de salida.
- El evento local de salida queda en outbox_evento. Su publicacion y el acuse
  automatico dependen del contrato acordado con el destinatario.

## Base y pruebas

La migracion 010_tramites_caducidad.sql agrega tablas locales y el tipo de salida
REDISTRIBUCION. Requiere v2 y las migraciones 003, 008 y 009.
Conserva los demas tipos y bloqueos; agrega una excepcion de devolucion autorizada
a las funciones de CU-10 y CU-11. Las tablas del tramite admiten solo lectura para
el escritor; los procedimientos restringidos realizan sus cambios.

TramitesCaducidadHttpTests cubre candidatos, permisos, aceptacion, reintento,
rechazo, canje de 10 piezas vencidas, reposicion de 10 nuevas y consulta de
referencias desde la replica. Tambien cubre rechazo documental de redistribucion
y rechazo del destino despues de salir. La prueba SQL comprueba que un despacho
ordinario de vencidos siga bloqueado despues de autorizar un canje.
La regresion completa en una base temporal aprobo 25 pruebas .NET y cinco
scripts SQL de CU-08 a CU-11 y CU-13. La base temporal fue eliminada al terminar.
