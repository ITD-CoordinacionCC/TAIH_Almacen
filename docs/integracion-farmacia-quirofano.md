# Integración de Farmacia y Quirófano con Almacén

Usar la URL base del ambiente compartido cuando se publique. Los ejemplos
usan marcadores deliberadamente. Las contraseñas y secretos se intercambian
por el canal acordado con Seguridad.

## Farmacia Central

El UUID provisional acordado es `00000000-0000-4000-8000-000000005109`.
El cuerpo de la requisición usa `moduloOrigen: "FARMACIA"`. El código
de identidad ante Seguridad es FAR. ISO 8601 con zona para `requeridaPara`.
Antes de probar, aplicar las migraciones faltantes hasta 021, revisar y
ejecutar `infra/postgres/v2/habilitar-farmacia-central.sql` en el entorno
autorizado y registrar las claves institucionales y presentaciones aprobadas.

### Registrar requisición

```http
POST {ALMACEN_URL}/api/solicitudes-insumos
Authorization: Bearer <JWT>
Content-Type: application/json
```

```json
{
  "borradorId": "b2222222-3333-4444-8555-666677778888",
  "areaSolicitanteId": "00000000-0000-4000-8000-000000005109",
  "moduloOrigen": "FARMACIA",
  "prioridad": "NORMAL",
  "partidas": [
    { "clave": "010000104200", "cantidad": 2, "clavePresentacion": "CAJA-30" }
  ]
}
```

`CAJA-30` es ilustrativa hasta que el catálogo del entorno la tenga habilitada.
Sin `clavePresentacion`, `cantidad` es la cantidad en unidades base.
Devuelve 201 al crear y 200 al reenviar el mismo borrador con los mismos
datos. Ejemplo de respuesta: `{"id":"<UUID>","folio":"<FOLIO_SOLICITUD>"}`.
Permiso: `almacen.solicitudes.crear`.

### Consultar seguimiento y comprobante

- `GET {ALMACEN_URL}/api/solicitudes-insumos/{folio}/seguimiento`.
  Resumen de ejemplo: `{"folio":"<FOLIO_SOLICITUD>","estado":"SURTIDA_PARCIAL","partidas":[{"clave":"010000104200","aprobada":60,"despachada":30,"pendiente":30}],"comprobantes":[{"folio":"<FOLIO_SALIDA>"}]}`.
- `GET {ALMACEN_URL}/api/solicitudes-insumos/{folio}/comprobantes/{folioSalida}`.
  Devuelve un archivo JSON. Ejemplo abreviado de una partida:
  `{"partidaSalidaId":"<UUID_DE_PARTIDA>","clave":"010000104200","numeroLote":"<LOTE>","fechaCaducidad":"2027-12-10","cantidadSurtida":30}`.
  Si no hay lote o caducidad, el campo respectivo se devuelve como nulo.
  El arreglo `empaques` conserva la equivalencia del despacho.

El permiso de consulta por área es `almacen.solicitudes.seguimiento`.
El alcance de área en el código actual se obtiene de `area_id` en el JWT.
Como Seguridad aún no incluye ese claim, falta resolver el vínculo de
identidad con el área para la prueba con sus tokens reales.

### Confirmar acuse

```http
POST {ALMACEN_URL}/api/salidas/{folioSalida}/acuse
Authorization: Bearer <JWT>
Content-Type: application/json
```

```json
{
  "partidas": [
    {
      "partidaSalidaId": "<UUID_DE_PARTIDA_DEL_COMPROBANTE>",
      "aceptada": 29,
      "rechazada": 1,
      "motivo": "Empaque dañado"
    }
  ]
}
```

Registrar todas las partidas del comprobante. Las cantidades son unidades
base y deben sumar lo despachado en cada una. Se requiere motivo para una
cantidad rechazada. Ejemplo de respuesta:
`{"folioSalida":"<FOLIO_SALIDA>","recibidoEn":"2026-12-10T19:00:00Z","aceptada":29,"rechazada":1}`.
Permiso `almacen.solicitudes.recibir` y ámbito del área de destino. Farmacia
registra la temperatura de arribo en su módulo. Una discrepancia queda en el
acuse y no genera un movimiento automático.

## Catálogo para Quirófano

`GET {ALMACEN_URL}/api/articulos/{claveArticulo}` utiliza
`almacen.catalogo.leer`. Ejemplo de respuesta cuando el catálogo real esté
cargado:

```json
{
  "data": {
    "type": "articulo",
    "attributes": {
      "claveArticulo": "ALM-EQ-MESA",
      "nombre": "Mesa quirúrgica",
      "tipo": "EQUIPO",
      "existencia": 1,
      "activo": true
    }
  }
}
```

El saldo del ejemplo es ilustrativo. Para equipo, se cuentan piezas
disponibles en CENTRAL. Para instrumental, se clasifica el artículo en la
categoría `INSTRUMENTAL`. Los demás insumos se publican como `INSUMO`.
La consulta no expone los números de inventario individuales. El identificador
por pieza acordado con Quirófano sigue el formato `INV-ALM-000001`.
Publicar las claves definitivas después de confirmar y cargar el catálogo.
El consumo por cirugía y la lectura del programa diario quedan fuera de
este cambio de catálogo.

## Autenticación y comprobaciones antes de publicar

Configurar `Seguridad__Url` con la URL de Discovery de Seguridad
(URL base del servicio) para activar RS256 y JWKS. Producción requiere
metadata por HTTPS. Las rutas conservan sus políticas de permisos. Faltan una
prueba con el JWT del entorno compartido y la resolución del ámbito por área.
No enviar `client_id` ni `client_secret` hasta que Seguridad habilite las
cuentas de servicio para integraciones reales.