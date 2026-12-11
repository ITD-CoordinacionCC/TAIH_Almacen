# Integración con Piso Hospitalario

- Piso enviará `moduloOrigen: "PH"` al crear requisiciones en `POST /api/solicitudes-insumos`.
- El área central provisional es `d0f089bf-a9c4-4d96-83b6-87279a7ce151`.
  Antes de la prueba, Almacén debe registrar ese UUID como área activa con módulo `PH`.
- El contrato provisional de Seguridad identifica a Piso como `HOS` en el JWT.
  La correspondencia de identidad `HOS` con el área autorizada de `PH`
  sigue pendiente de implementar y verificar con un token real.
- Piso conserva habitación y cama en su módulo y los vincula al folio de
  la requisición. La entrega se hace en el área central.

Piso buscará artículos con `GET /api/catalogo/insumos?q=...` y consultará
el pedido con `GET /api/solicitudes-insumos/{folio}/seguimiento`.
Las cantidades del pedido se expresan en unidad base. Falta cargar y compartir
las claves y presentaciones confirmadas, en especial las de pañales.

El acuse se registra en Almacén. El campo acordado `recibioPersonalUuid`,
separado de la identidad de quien registra el acuse, sigue pendiente.
Piso simula el reporte de fallas hasta que se acuerden su ruta, datos y estados.
Las devoluciones quedan fuera de esta primera integración.