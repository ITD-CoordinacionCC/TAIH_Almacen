# Integración de Almacén con Urgencias y Expediente Clínico

## Urgencias

El área temporal URG en el entorno local es
`a996c0a7-cef4-4540-a59a-653a49bf41fd`. Antes de la prueba compartida,
habilitarla en la base de ese entorno y acordar con Seguridad el JWT de servicio
y su ámbito. No se necesitan credenciales en el repositorio.

| Operación | Ruta | Permiso |
|---|---|---|
| Buscar un insumo activo por nombre o clave | GET /api/catalogo/insumos?q=gasa | almacen.solicitudes.crear |
| Registrar una requisición | POST /api/solicitudes-insumos | almacen.solicitudes.crear |
| Consultar seguimiento | GET /api/solicitudes-insumos/{folio}/seguimiento | almacen.solicitudes.seguimiento |
| Descargar comprobante | GET /api/solicitudes-insumos/{folio}/comprobantes/{folioSalida} | almacen.solicitudes.seguimiento |
| Confirmar recepción | POST /api/salidas/{folioSalida}/acuse | almacen.solicitudes.recibir |

La requisición URG nueva devuelve 201 y el reintento idéntico devuelve 200,
ambos con el mismo `data.attributes.folio`. Conservar el mismo `borradorId`
y los mismos datos al reintentar.

El comprobante proporciona `partidaSalidaId` para identificar cada línea del
acuse, incluido su lote. El JWT de acuse debe identificar al receptor en
`sub` y a su área en `area_id`. Ejemplo de cuerpo:

```json
{
  "partidas": [
    {
      "partidaSalidaId": "<UUID_DE_PARTIDA_DEL_COMPROBANTE>",
      "aceptada": 5,
      "rechazada": 1,
      "motivo": "Empaque dañado"
    }
  ]
}
```

Las cantidades se expresan en unidad base. Aceptadas y rechazadas deben sumar
la cantidad despachada. Un acuse idéntico devuelve el resultado previo. Una
salida ajena al área devuelve 404. Una diferencia se registra sin devolver
inventario automáticamente. Las rutas nuevas se verificaron localmente.

## Expediente Clínico (EXP-10)

Consulta de prueba acordada:

```http
GET /api/estadisticas/atenciones?desde=2026-12-01&hasta=2026-12-07&agruparPor=servicio,especialidad,derechohabiencia
Authorization: Bearer <TOKEN_DE_SERVICIO_ALM>
```

La URL base debe ser accesible desde Almacén. El token compartido de servicio
lo gestiona Seguridad, con rol SERVICIO y módulo ALM.

Leer `data.attributes.total` para el total y `data.attributes.filas` para
los grupos devueltos. El rango incluye ambas fechas y admite hasta 366 días.
Cada atención equivale a una nota registrada. La derechohabiencia corresponde
a la categoría actual. Conservar PENDIENTE_VERIFICAR separada y usar los
totales únicamente como referencia para planear insumos. Si se omite
agruparPor, usar solo el total informado.

Para la prueba conjunta, confirmar una URL accesible y un token de ALM,
consultar un periodo corto y verificar los códigos de servicio recibidos.