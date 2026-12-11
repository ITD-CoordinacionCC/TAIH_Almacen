# Integración con Piso Hospitalario

- Piso enviará `moduloOrigen: "HOS"` al crear requisiciones en `POST /api/solicitudes-insumos`.
- El área central provisional es `d0f089bf-a9c4-4d96-83b6-87279a7ce151`.
  Antes de la prueba, Almacén debe registrar ese UUID como área activa con módulo `HOS`.
- Seguridad y las solicitudes usan `HOS`. La cuenta configurada es `piso`,
  con `sub` y `client_id` iguales a `piso` y `rol: SERVICIO`.
  Falta verificar el token real contra la instancia de Seguridad acordada.
- Piso conserva habitación y cama en su módulo y los vincula al folio de
  la requisición. La entrega se hace en el área central.

Piso buscará artículos con `GET /api/catalogo/insumos?q=...` y consultará
el pedido con `GET /api/solicitudes-insumos/{folio}/seguimiento`.
Las cantidades del pedido se expresan en unidad base. Falta cargar y compartir
las claves y presentaciones confirmadas, en especial las de pañales.

El acuse se registra en Almacén. El campo acordado `recibioPersonalUuid`,
separado de la identidad de quien registra el acuse, sigue pendiente.
Piso puede probar los reportes de fallas cuando esté habilitada la configuración del CU-50.
Las devoluciones quedan fuera de esta primera integración.
## Reportes de falla de Piso (CU-50 de Almacén)

Almacén recibe el reporte, registra la resolución que le informen y la
publica para consulta de Piso. El operador de Piso decide la disponibilidad
de su cama. La reparación queda fuera del alcance.

Aplicar `024_reportes_mantenimiento_piso.sql` y dar de alta el área de
pruebas de Piso como módulo `HOS` en `almacen.area_ref`. En
`Seguridad:CuentasServicio:<client_id>` configurar `Modulo=HOS`,
`ModuloOrigen=HOS`, `AreaId`, un `SolicitanteId` estable y los permisos
`almacen.mantenimiento.crear` y `almacen.mantenimiento.consultar`.

Con su token de servicio, Piso envía `POST /api/reportes-mantenimiento`.

```json
{
  "folioReferencia": "HOS-MT-2026-000001",
  "habitacion": "204",
  "cama": "B",
  "equipo": "Bomba de infusión",
  "numeroInventario": "INV-ALM-000001",
  "folioEntrega": null,
  "descripcion": "Equipo reportado fuera de servicio.",
  "prioridad": "NORMAL",
  "reportadoPorUuid": "10000000-0000-4000-8000-000000000001"
}
```

El alta devuelve `201`, el folio de Almacén y estado `ABIERTO`.
Repetir los mismos datos devuelve `200` con el mismo folio. Reutilizar
la referencia con otros datos devuelve `409`.

Un `ALM_SUPERVISOR_ALMACEN` consulta los reportes abiertos en
`GET /api/reportes-mantenimiento?desplazamiento=0` (50 por página) y registra el cierre mediante
`PATCH /api/reportes-mantenimiento/{folio}/resolucion` con el cuerpo
`{"equipoDisponible":true,"resolucion":"Disponibilidad confirmada."}`.

Piso consulta `GET /api/reportes-mantenimiento/{folio}` con su token de
servicio. Al cerrar, la respuesta incluye `folio`, `estado: "CERRADO"`,
`equipoDisponible` y `resolucion`. Piso libera la cama solo con
`equipoDisponible: true`.
