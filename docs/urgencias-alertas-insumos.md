# Alertas de insumos para Urgencias

Aplicar en una base v2 con las migraciones de recepción y las de reabasto
la migración `018_alertas_urgencias.sql`. El Compose v2 la incluye para
volúmenes nuevos. Las bases existentes requieren aplicarla una vez en la principal.

El evaluador revisa cada 30 segundos los artículos configurados en
`almacen.insumo_critico_urgencias`. La configuración corresponde al administrador
de Almacén. Registrar allí los UUID acordados con Urgencias.
La disponibilidad corresponde al inventario CENTRAL activo y ordinario,
descontando reservas, cuarentena y compromisos autorizados pendientes.
La política de caducidad de la unidad debe estar configurada.

Cada episodio de agotamiento genera un aviso. El primer acuse se conserva.
La recuperación cierra el episodio y un agotamiento posterior genera otro.
Desactivar un artículo crítico también cierra su aviso. El flujo carece de
escalamiento automático.

## Consulta

`GET /api/alertas-insumos?moduloDestino=URG&estado=PENDIENTE`

Requiere Bearer JWT válido con claim `modulo=URG` y rol `SERVICIO`, `URG_ENFERMERO` o `URG_MEDICO`.
Devuelve una lista de avisos con `id`, `articuloId`, `clave`, `insumo`,
`disponibilidad`, `fechaDeteccion`, `moduloDestino` y `rolDestino`.
Sin avisos devuelve `[]`. La lectura usa la réplica y puede reflejar cambios
con el retraso de replicación.

## Acuse

`POST /api/alertas-insumos/{id}/acuse`

Cuerpo JSON `{"personalUuid":"UUID-del-usuario"}`.
El UUID debe coincidir con el claim `personalUuid` del token. El acuse requiere `modulo=URG` y rol `URG_ENFERMERO` o `URG_MEDICO`. El rol `SERVICIO` se rechaza para el acuse. La identidad es validada
por la API. Devuelve 204, 403 para identidad no autorizada y 404 para ID inexistente.
Repetir un acuse conserva la primera persona y fecha.
El acuse retira el aviso de pendientes. La disponibilidad se recupera por separado.

## Pendiente para conexión conjunta

Urgencias debe proporcionar los UUID o claves de insumos críticos y confirmar
los campos de rol e identidad de su token, junto con el emisor de autenticación.
La URL base y la configuración de confianza del token se acuerdan en el entorno
de integración. Las rutas se implementaron localmente y requieren publicación
para poder consultarse desde otro equipo.
