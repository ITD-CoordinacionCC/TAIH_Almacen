# Ajustes de base de datos pendientes

Estos cambios se aplicarán juntos cuando el equipo cierre los casos de uso. El archivo SQL v2 no se modifica por cada CU.

## CU-14: recibir solicitud

- Guardar `borrador_id` como UUID único en `requisicion_interna`. Hoy la idempotencia usa un folio derivado del UUID y devuelve conflicto ante una colisión.

## CU-15: evaluar solicitud

- Agregar `motivo_no_autorizacion` a `requisicion_detalle` para consultar directamente el motivo de cada partida reducida. Hasta entonces, los motivos se conservan en `bitacora.detalle` en la misma transacción que la decisión.
- Agregar el estado `DEVUELTA` a `requisicion_interna` y definir cómo se corrige y reenvía el mismo folio. Por ahora, `DEVOLVER` cierra el folio como `RECHAZADA`, registra `SOLICITUD_DEVUELTA` en la bitácora y requiere un borrador nuevo para la corrección.
- Separar en el encabezado los campos de rechazo y devolución. El esquema actual solo ofrece `motivo_rechazo` y `autorizado_por` para ambos resultados.

Antes de dar CU-15 por verificado de extremo a extremo, ejecutar pruebas de integración contra PostgreSQL con el esquema definitivo.
