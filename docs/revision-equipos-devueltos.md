# Revision tecnica de equipos devueltos

La devolucion deja la pieza en Almacen con `bloqueado_revision=true`. La
condicion BUENA al recibirla no sustituye el dictamen tecnico ni libera la pieza.

El supervisor registra el dictamen despues de la revision fisica. Necesita rol
`ALM_SUPERVISOR_ALMACEN`, modulo `ALM` y permiso `almacen.equipos.revisar`.
El motivo debe identificar la referencia tecnica y justificar el resultado.
No se concede esta operacion al almacenista ni a las cuentas de otros modulos.

## Instalacion

Aplicar `026_revision_equipos_devueltos.sql` despues de 025 en la base del
ambiente correspondiente. Es una migracion de una sola aplicacion, sin borrar
prestamos existentes. Actualizar tambien los permisos del supervisor.

## Pantalla y contrato

En Mantenimiento, **Revision de equipos devueltos** muestra numero de inventario,
clave, ubicacion, estado, fecha y condicion del retorno.

- `GET /api/revisiones-equipo?desplazamiento=0`: hasta 50 pendientes con version actual.
- `POST /api/revisiones-equipo/{equipoId}`: registrar dictamen.

```json
{
  "operacionId": "11111111-1111-4111-8111-111111111111",
  "version": 4,
  "decision": "APTO",
  "motivo": "Referencia del dictamen tecnico y resultado de la prueba funcional"
}
```

Usar UUID nuevo por dictamen y version del listado. Motivo obligatorio, hasta
1000 caracteres. Decisiones:

- `APTO`: quita el bloqueo y establece DISPONIBLE si la pieza sigue en Almacen,
  sin reservas ni asignaciones abiertas, con articulo y ubicacion CENTRAL activos.
  Sale de la bandeja y puede reservarse para otro prestamo.
- `REQUIERE_MANTENIMIENTO`: conserva bloqueo y establece EN_MANTENIMIENTO.
  Sigue en la bandeja; tras repararla, registrar un nuevo APTO con version actual.

Repetir la operacion con la misma pieza, version, decision, motivo y actor
devuelve el resultado original sin duplicar evidencia. Datos diferentes con
la misma operacion, o version obsoleta, devuelven 409. Un reintento antiguo no
modifica una nueva reserva o entrega.

El cambio y su evidencia son atomicos: se conserva asignacion de retorno,
version de origen, actor, fecha, motivo, historial, bitacora y evento outbox.
El escritor no puede editar directamente los dictamenes.

Cerrar un reporte de falla de Piso no desbloquea piezas devueltas: requiere
el dictamen explicito. Trabajo Social conserva el seguimiento DEVUELTO del
prestamo; esta revision controla la disponibilidad interna posterior.

## Verificacion

`python scripts/probar_recepcion_pendientes.py` aplica 026 en una base temporal
y prueba reintentos, mantenimiento y posterior liberacion, nueva reserva,
concurrencia, version obsoleta, permisos, articulo inactivo y equipo sin retorno.
No aplica la migracion a `hsp_almacen`.
