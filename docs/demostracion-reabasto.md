# Reabasto con varios materiales

## Preparar una base de demostración

Utiliza una base v2 de pruebas con las migraciones hasta la 026. Aplica una vez la migración 027_reabasto_partidas.sql a esa base. En instalaciones con volumen existente, reiniciar Docker conserva la base y sus migraciones anteriores. En PowerShell, desde el repositorio y con el entorno de Compose configurado, sustituye el nombre de la copia por el de tu base de demostración.

```powershell
$baseDemo = 'nombre_de_la_copia'
$env:ALMACEN_BASE_APLICACION = $baseDemo
$dc = @('-f','compose.almacen-v2.yaml','-f','compose.aplicacion-local.yaml')
$OutputEncoding = [Text.UTF8Encoding]::new($false)
Get-Content -Raw -Encoding utf8 TAIH_Almacen.Api.Infraestructura/PostgreSql/Migraciones/027_reabasto_partidas.sql | docker compose @dc exec -T principal psql -X -v ON_ERROR_STOP=1 -U almacen_admin -d $baseDemo
```

Para cada escenario elige TOTAL, PARCIAL o RECHAZO en la terminal que administra la API. Usa claves distintas por escenario para partir de las mismas existencias. La selección queda fuera de la pantalla del almacén. Cambiarla conserva las decisiones ya registradas.

```powershell
$env:ALMACEN_REABASTO_ESCENARIO = 'PARCIAL'
$clave = 'DEMO-' + $env:ALMACEN_REABASTO_ESCENARIO
Get-Content -Raw -Encoding utf8 infra/postgres/v2/datos-prueba-reabasto.sql | docker compose @dc exec -T principal psql -X -v ON_ERROR_STOP=1 -v clave_demo=$clave -U almacen_admin -d $baseDemo
docker compose @dc up -d --build api frontend
```

## Hacer el recorrido desde el navegador

1. Abre el frontend local (puerto habitual 5081). Entra con **Supervisor de prueba** en el entorno local habilitado o con una cuenta autorizada para gestionar reabasto. Para confirmar entregas también necesitas el permiso de recepción.
2. En **Reabastecer insumos**, pulsa **Consultar faltantes**. Para PARCIAL selecciona **DEMO-PARCIAL** y **DEMO-PARCIAL-2**. En TOTAL y RECHAZO, selecciona las dos claves correspondientes. Cada material empieza con 8 piezas. Indica 8 piezas para el primero y 6 para el segundo.
3. Pulsa **Revisar selección** y luego **Enviar solicitud**. Copia el folio REA que comparten ambas partidas. La respuesta automática incluye el motivo. El físico sigue siendo 8 y 8.
4. En TOTAL deben quedar autorizadas 8 y 6. En PARCIAL se autorizan 4 y 3. En RECHAZO ambas quedan a cero y la acción de recibir queda oculta. La simulación parcial divide cada cantidad por dos y redondea hacia abajo a piezas enteras si se pidieron cantidades enteras. Si todas son de una pieza, el resultado autorizado es cero.
5. En PARCIAL pulsa **Registrar recepción de este reabasto**. Conserva su orden de referencia. Escribe un folio de recepción y documento únicos, por ejemplo REC-PARC-01 y FACT-PARC-01. Busca **Proveedor de reabasto de prueba**. Para cada renglón elige la ubicación **REA-PRUEBA** del almacén CENTRAL. Registra 2 piezas del primero y quita el segundo de esta entrega. Valida 2 aceptadas, 0 rechazadas y 0 retenidas. Confirma la entrada.
6. Vuelve a **Reabastecer insumos**, consulta el folio y verifica el físico de 10 y 8. Quedan pendientes de recibir 2 y 3. En una segunda recepción con otro comprobante, registra, valida y confirma esas cantidades. El seguimiento queda RECIBIDA y el físico en 12 y 11. Si la réplica todavía muestra el estado anterior, vuelve a consultar.
7. En TOTAL puedes recibir 8 y 6 para terminar con 16 y 14. En RECHAZO verifica que el físico permanece en 8 y 8. Una recepción que intente acreditar más de lo autorizado para un material debe fallar completa.

## Verificación automatizada

Ejecuta `python scripts/probar_recepcion_pendientes.py` con Docker y el entorno local configurados. Crea una base temporal. La prueba de seguimiento de reabasto incluye folios históricos, solicitudes simultáneas con el mismo identificador, cambio del cuerpo en un reintento, confirmaciones repetidas y entradas superiores al saldo autorizado.
