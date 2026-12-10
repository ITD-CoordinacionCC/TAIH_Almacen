# CU-18 Sustitución autorizada de insumos

Aplicar la migración 019 después de 018. El borrador en docs es un antecedente,
no un segundo script de instalación.

Almacén registra previamente las equivalencias aprobadas en
`almacen.equivalencia_insumo`. Cada fila vincula el artículo original con
una presentación sustituta, define las unidades originales que cubre una
presentación y deja constancia del aprobador, la vigencia y si exige dictamen.
La carga inicial se hace por personal autorizado de base de datos. No se
crearon equivalencias de uso clínico por defecto.

| Ruta | Cuerpo | Permiso |
|---|---|---|
| POST /api/sustituciones | partidaId, equivalenciaId, presentaciones | almacen.sustituciones.gestionar |
| POST /api/sustituciones/{id}/conformidad | aceptada, evidencia, motivo | almacen.sustituciones.gestionar |
| POST /api/sustituciones/{id}/dictamen | aceptada, evidencia, motivo | almacen.sustituciones.dictaminar |
| POST /api/sustituciones/{id}/despacho | operacionId, existenciaId | almacen.solicitudes.despachar |

Almacén registra la conformidad recibida del área con evidencia. En el
despacho se vuelve a comprobar el faltante original, incluidas sus reservas
vigentes, y se bloquea la existencia del sustituto durante la transacción.
Esta primera versión toma la cantidad completa de la propuesta de una sola
existencia. No mantiene una reserva anticipada del sustituto. Si el saldo
no alcanza, el despacho devuelve un conflicto y conserva la propuesta.

El movimiento descuenta las unidades base del sustituto y acredita a la
partida original su cantidad equivalente. El comprobante conserva ambas
claves y cantidades. El reintento con la misma operación y existencia
devuelve el mismo comprobante.