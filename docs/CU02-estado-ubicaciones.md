# CU-02 Configurar ubicaciones de almacenamiento

La inactivación conserva la ubicación, sus existencias en cero y sus movimientos
históricos. Se permite únicamente después de resolver el saldo y el trabajo
pendiente. La configuración incluye almacén, zona, ubicación, perfil admitido y
capacidad, y publica el mapa operativo como una lista consultable por la API.

## Instalación

Aplicar una vez `022_estado_ubicaciones.sql` en la principal después de las
migraciones hasta 021. Después aplicar `023_configuracion_ubicaciones.sql`, antes
de desplegar la API que llama a las funciones nuevas.
La migración no cambia de base ni modifica saldos. Rechaza la instalación si
ya hay ubicaciones inactivas con saldo o pendientes, para conciliar esos datos
sin reactivarlos o borrarlos automáticamente.

Los volúmenes existentes de Docker no ejecutan migraciones al reiniciar. Esta
migración debe aplicarse expresamente, con una cuenta administradora. El
preparador de pruebas la instala solamente dentro de su base temporal.

## Zona, perfil y capacidad

`POST /api/ubicaciones` conserva los campos anteriores y acepta `zona`,
`capacidadMaxima` y `unidadCapacidad`. Cada ubicación tiene un perfil de
resguardo (`condicion`): AMBIENTE, REFRIGERADO, CONTROLADO o INFLAMABLE.

```json
{
  "almacen":"CENTRAL",
  "clave":"A-01-01",
  "zona":"PASILLO-A",
  "condicion":"AMBIENTE",
  "capacidadMaxima":100,
  "unidadCapacidad":"PZA"
}
```

La capacidad se expresa en una única unidad base registrada en el catálogo.
No se suman PZA con KG o LT, ni cajas con piezas sin conversión. Para una
ubicación con capacidad configurada, todos sus artículos deben usar esa unidad;
cada equipo en custodia ocupa una unidad de su unidad de catálogo. Esto es un
límite operativo de cantidades, no una estimación de volumen físico, peso o
compatibilidad química entre materiales de igual perfil.

Los campos nuevos son opcionales para conservar los clientes anteriores.
Las ubicaciones anteriores tienen `zona: SIN-ASIGNAR` y capacidad sin configurar;
no se inventa un límite para ellas ni se reasignan sus existencias.

`PATCH /api/ubicaciones/{id}/configuracion` cambia la configuración con el mismo
permiso de gestión. Requiere zona, condición, motivo y capacidad/unidad juntas
o ambas nulas. Rechaza reducir el límite por debajo de lo ocupado o cambiar a
un perfil/unidad incompatible con el saldo. Registra el cambio en bitácora.

```json
{"zona":"PASILLO-A","condicion":"AMBIENTE","capacidadMaxima":100,"unidadCapacidad":"PZA","motivo":"Plano validado"}
```

`GET /api/ubicaciones?almacen=CENTRAL` publica zona, ubicación, estado, perfil,
capacidad máxima, unidad, ocupación y capacidad disponible. Cuando no hay un
límite configurado, ocupación/disponible se devuelven en null para no presentar
una suma de unidades potencialmente distintas.

`GET /api/ubicaciones/alternativas?articuloId={uuid}&cantidad=5&almacen=CENTRAL&excluirId={uuid}`
propone destinos activos con perfil/unidad compatibles y capacidad suficiente.
La consulta usa la réplica y es orientativa: la escritura revalida el destino
en la principal. Una ubicación llena o incompatible rechaza el ingreso incluso
por SQL con el escritor; dos ingresos simultáneos no pueden exceder el límite.

## Operación

```http
PATCH /api/ubicaciones/{id}/estado
Authorization: Bearer <token>
Content-Type: application/json

{"activo":false,"motivo":"Zona fuera de servicio"}
```

Requiere `almacen.ubicaciones.gestionar` e identidad UUID del responsable. Devuelve
200 con `id`, `activo` y `modificado`; repetir el estado ya aplicado devuelve
`modificado:false`, sin una segunda entrada de auditoría. Reactivar usa la misma
ruta con `activo:true` y motivo. No se libera ni se traslada saldo automáticamente.

Datos incompletos devuelven 400, identidad inválida 401, permiso ausente 403,
ubicación inexistente 404 y saldo/tareas sin resolver 409.

## Pendientes que impiden inactivar

- Cantidades físicas positivas, aunque estén reservadas o retenidas.
- Equipos en custodia `ALMACEN` o `RESERVADO`.
- Partidas de recepción con destino en la ubicación, sin confirmación y cuya
  recepción no esté rechazada.
- Inventarios planificados o abiertos que incluyan la ubicación, mientras el
  conteo no esté cerrado o cancelado.
- Mermas sin disposición final.
- Transferencias autorizadas con origen o destino en la ubicación, en estado
  `PREPARADA`, `DESPACHADA` o `RECIBIDA`, pendientes de cierre/conciliación.

Las ubicaciones inactivas rechazan nuevas existencias y tareas de estas clases.
Los movimientos históricos permanecen consultables. Los cambios por la API
guardan usuario, fecha, estado anterior, nuevo estado y motivo en la bitácora,
sin conceder al escritor permiso de escritura directa sobre ella.

## Concurrencia y pruebas

El cambio de estado bloquea la fila de ubicación. Las altas o modificaciones
de saldo y tareas toman bloqueos compartidos sobre las ubicaciones afectadas,
ordenados por UUID. Si entra saldo primero, la inactivación vuelve a comprobar
los pendientes; si se inactiva primero, la entrada posterior se rechaza.

`EstadoUbicacionesHttpTests.cs` comprueba permisos, validación, conflicto con
saldo, inactivación de zona vacía, reactivación, histórico, auditoría, conteo,
recepción, equipo, merma, transferencia y ambas direcciones de concurrencia.
La prueba original del escritor también permanece activa.
`CapacidadUbicacionesHttpTests.cs` agrega mapa y configuración, alternativas,
capacidad/perfil/unidades y competencia de entradas de artículos distintos.

```powershell
python scripts/probar_recepcion_pendientes.py
```

La prueba pendiente de reintento de devoluciones CU-23 es independiente de este
cambio y no se omite ni se altera para obtener una suite completamente verde.
