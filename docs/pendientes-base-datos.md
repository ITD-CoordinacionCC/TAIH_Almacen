# Ajustes de base de datos pendientes

Estos cambios se aplicarán juntos cuando el equipo cierre los casos de uso. El archivo SQL v2 no se modifica por cada CU.

## CU-14: recibir solicitud

- Guardar `borrador_id` como UUID único en `requisicion_interna`. Hoy la idempotencia usa un folio derivado del UUID y devuelve conflicto ante una colisión.

## CU-15: evaluar solicitud

- Agregar `motivo_no_autorizacion` a `requisicion_detalle` para consultar directamente el motivo de cada partida reducida. Hasta entonces, los motivos se conservan en `bitacora.detalle` en la misma transacción que la decisión.
- Agregar el estado `DEVUELTA` a `requisicion_interna` y definir cómo se corrige y reenvía el mismo folio. Por ahora, `DEVOLVER` cierra el folio como `RECHAZADA`, registra `SOLICITUD_DEVUELTA` en la bitácora y requiere un borrador nuevo para la corrección.
- Separar en el encabezado los campos de rechazo y devolución. El esquema actual solo ofrece `motivo_rechazo` y `autorizado_por` para ambos resultados.

Antes de dar CU-15 por verificado de extremo a extremo, ejecutar pruebas de integración contra PostgreSQL con el esquema definitivo.

## CU-16: verificar reservas en PostgreSQL

- Comprobar que reservar 8 de 20 deja 20 fisicas, 8 reservadas y 12 libres.
- Ejecutar dos reservas concurrentes contra el mismo saldo y comprobar que no lo superan.
- Reintentar una reserva y verificar que no se dupliquen cantidades.
- Verificar folio y fecha de solicitudes programadas, incluyendo el descarte de lotes que caduquen antes de la fecha requerida.

## CU-17: surtimiento parcial

- Verificado por HTTP: dos despachos conservan sus comprobantes y completan el faltante.
- Definir como registrar el cierre del faltante con motivo sin reducir la cantidad originalmente autorizada.

## CU-18: sustitucion autorizada

- Definir la fuente oficial para la equivalencia entre articulos y presentaciones, su factor de conversion y vigencia.
- Persistir la propuesta vinculada a la partida original y al folio, con el articulo y la presentacion sustitutos, cantidad, conformidad del area y dictamen cuando corresponda.
- Registrar autores, fechas y motivos de las decisiones. La reserva y el despacho deben usar el sustituto solo tras la autorizacion.

Decision CU-18: Almacen administra el catalogo de equivalencias aprobadas.
El area solicitante registra su conformidad y un validador competente emite
dictamen solo cuando la equivalencia lo requiere. El borrador
`cu-18-equivalencias-borrador.sql` queda fuera de los scripts de arranque.
Antes de publicarlo, definir los permisos por actor e integrar las operaciones
en la API. Al crear una propuesta, verificar vigencia, coincidencia del
articulo original, articulos distintos y cantidad equivalente dentro del
faltante, en una transaccion que bloquee la partida.

### Para retomar CU-18

- Conectar en la API el catalogo, la propuesta, la conformidad del area y el dictamen.
- Probar en PostgreSQL y Postman una sustitucion aprobada, una rechazada y una que siga esperando dictamen. Confirmar que solo la aprobada puede pasar a reserva y despacho.
- Revisar el borrador SQL en una base temporal antes de incorporarlo a la migracion acordada.

## CU-19: confirmar salida y generar comprobante

- Revalidar articulo, lote, cantidad, destino y vigencia de la reserva dentro de la transaccion del despacho.
- Verificado por HTTP: 8 despachadas y 2 pendientes. El reintento devuelve el mismo folio y no vuelve a descontar.
- Verificado por HTTP: un segundo despacho de 2 completa la solicitud y conserva ambos comprobantes.

## CU-23: devolucion interna

- Agregar una referencia relacional desde devolucion_area a salida_detalle, y columnas para condicion y resolucion. Por ahora el vinculo y la inspeccion quedan en bitacora en la misma transaccion.
- La opcion MERMA registra una propuesta para autorizacion. La aprobacion y disposicion se completan en el flujo de mermas.

## CU-24: transferencia entre almacenes

- La autorizacion, vigencia y ubicaciones quedan en bitacora. Revisar si el esquema definitivo debe guardar estos datos directamente en la transferencia.
- El despacho deja un evento en outbox. Queda pendiente conectar el publicador y acordar con el receptor la cancelacion o perdida posterior al despacho.

## CU-25: recepcion de transferencia

- Verificado por HTTP: 20 enviadas, 18 ingresadas, 2 en diferencia abierta. Reintentar la misma recepcion conserva una entrada y un evento.
- Integracion v2: CU-25 confirma la recepcion unica capturada por CU-07, clasificada por CU-06 y con origen documental revisado. Ya no registra una segunda entrada. Ver integracion-recepcion-surtimiento.md.
- Conectar el publicador y acordar con origen el cierre de diferencias abiertas y el tratamiento fisico de unidades no aceptadas.

## CU-30: reporte de mermas

- El expediente enlaza en bitacora el detalle del conteo o la retencion de inventario. Evaluar referencias directas en el esquema definitivo.
- Cuando se vincula a un conteo, el expediente no modifica existencias. CU-31 debe respetar este vinculo y reconocer que el ajuste corresponde al conteo.

## CU-32: retiro de lote

- El inicio guarda la trazabilidad en bitacora, libera reservas, retiene existencias actuales y deja un evento pendiente de publicacion.
- El expediente permite consultar y confirmar cantidades por destino y cerrar con responsable y evidencia. La publicacion del evento y la escalacion automatica siguen pendientes.
- Verificado en PostgreSQL con ROLLBACK: cu-32-bloqueo-retiro-borrador.sql impide aumentar el saldo y despachar un lote retirado incluso tras el cierre. La proteccion del borrador ya esta incorporada en 017_integracion_transferencias_retiros.sql; no ejecutar ambos scripts. El bloqueo persiste tras el cierre administrativo. Acordar un flujo separado para recibir fisicamente devoluciones del lote retirado sin reincorporarlas a disponible.