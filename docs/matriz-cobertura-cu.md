# Auditoría del catálogo completo de Almacén

Revisión del 11 de diciembre de 2026. Se revisaron las 49 fichas activas CU-01 a CU-49 y se separaron los anexos CU-50 a CU-53. El núcleo de inventario tiene evidencia amplia; todavía hay diferencias funcionales y dependencias de integración. Esta matriz no declara cerrado el catálogo completo.

## Fuente y versión revisadas

- Catálogo: `Casos_de_uso_Almacen.docx`, SHA-256 `ce29672714a4a8d0aa6d56b68d32285a5dc75ebb64649f109ff23d8a56c117f7`. La copia de Descargas coincide byte por byte con la de WhatsApp indicada por el usuario.
- No se mezclaron los otros documentos de Descargas que contienen catálogos distintos.
- Base del código auditado: `3a7c990`, más la implementación de revisión de equipos y migración 026 incluida en esta entrega.
- Prioridades extraídas de las fichas: P0: 34, P1: 10, C: 5.

## Qué significa la cobertura

Se buscó evidencia del criterio de aceptación de cada ficha y se contrastó con el flujo, excepciones, implementación y pruebas. Una prueba puede cubrir varios CU. Una ficha puede tener su criterio principal probado y conservar alternativas o integraciones pendientes. No se confunde falta de prueba con ausencia de código.

- **LOCAL**: criterio principal y núcleo con evidencia local; no significa certificación de todos los flujos ni de producción.
- **INTEGRACION**: hay evidencia local del criterio; faltan datos, actores o intercambios con contrapartes reales para cerrar la ficha.
- **PARCIAL**: se identificó una función, alternativa o alcance de ensayo pendiente concreto, aun teniendo evidencia del núcleo.

Resultado actualizado tras ampliar CU-43 hasta 026: **5 PARCIAL**, **20 LOCAL**, **24 INTEGRACION**. No es un porcentaje de líneas ni un porcentaje de cumplimiento total.

## Evidencia ejecutada

- Regresión renovada para esta auditoría: **114/114 pruebas .NET y nueve scripts SQL aprobados**, sin omisiones; esquema temporal con migraciones hasta 026. Log local en `TestResults/auditoria-cu-20261211/regresion.log`.
- Los criterios principales de **48 fichas tienen pruebas específicas dentro de la suite**. CU-43 tiene un ensayo separado aprobado, ampliado hasta 026, con datos de reportes, préstamos, reservas y dictámenes. Así, las 49 fichas tienen evidencia del criterio principal; esto no cierra automáticamente todas sus variantes ni las integraciones reales.
- La aprobación de las pruebas no equivale a comprobar 49 recorridos visuales ni la integración entre todos los módulos desplegados.
- La identidad y los destinatarios externos se sustituyen por tokens/identidades y canales controlados en la suite. PostgreSQL y su réplica sí se ejercitan en la regresión aislada.

## Pendientes que cambian la conclusión

1. **CU-01:** la API ofrece búsqueda/consulta de insumos; no encontré alta, edición ni desactivación por API. El test de inactividad prepara el cambio por SQL. Definir si el catálogo lo administra otro módulo o completar su administración aquí.
2. **CU-15:** autorización parcial, motivo y separación de funciones están probados. DEVOLVER usa RECHAZADA y exige borrador nuevo; no está demostrada la suplencia autorizadora. Acordar el comportamiento y añadir evidencia de esa alternativa.
3. **CU-24 y CU-25:** despacho y entrada parcial funcionan. Falta cerrar con la contraparte las diferencias y el tratamiento de cancelación/pérdida en tránsito. La entrega automática de esos eventos no está conectada al trabajador actual.
4. **CU-32:** hay rastreo, bloqueo y confirmación por destino; falta comprobar notificación y escalamiento automático a áreas sin respuesta.
5. **CU-43, seguimiento resuelto localmente:** el ensayo se amplió hasta 026 y aprobó preservación de reportes, préstamos, reservas, dictámenes y permisos críticos, así como rechazo de inconsistencias. Queda validar el procedimiento y objetivos sobre infraestructura y respaldos reales.
6. **Permisos y operación:** `appsettings.json` solo asigna permisos a almacenista y supervisor. Varias operaciones de catálogos, calidad, planeación, auditoría, apertura y contingencia requieren permisos no incluidos en esos dos perfiles. Las pruebas los inyectan explícitamente; falta asignarlos a los responsables reales en SEG, sin concederlos todos al almacenista.
7. **Producción:** acordar documentos, umbrales, equivalencias, fichas clínicas, turnos, canales y datos de arranque. Esto es configuración/validación de negocio y no implica reescribir los CU que ya tienen núcleo probado.

Evidencia de los hallazgos: [consulta del catálogo](../TAIH_Almacen.Api/Controllers/CatalogoInsumosController.cs), [trabajador automático limitado a ALERTA_OPERATIVA](../TAIH_Almacen.Api.Infraestructura/PostgreSql/Escritura/DespachoIntegraciones.cs), [alcance del ensayo de recuperación](../scripts/probar_recuperacion_aislada.py#L50), [perfiles configurados](../TAIH_Almacen.Api/appsettings.json).

## Matriz de las 49 fichas

| CU | Prioridad | Caso | Estado | Resultado comprobado | Prueba principal |
|---|---|---|---|---|---|
| CU-01 | P0 | Administrar el catálogo de insumos | PARCIAL | Clave inactiva rechazada en solicitud nueva; histórico conservado. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L185) |
| CU-02 | P0 | Configurar ubicaciones de almacenamiento | LOCAL | Estado, saldo, tareas abiertas, capacidad, perfiles y concurrencia tienen pruebas específicas. | [EstadoUbicacionesHttpTests](../TAIH_Almacen.Api.Test/Integracion/EstadoUbicacionesHttpTests.cs#L27) |
| CU-03 | P0 | Monitorear entregas previstas | INTEGRACION | Fecha y pendientes; reimportación y excepciones conservan referencia y un folio. | [ExcepcionesEntregaHttpTests](../TAIH_Almacen.Api.Test/Integracion/ExcepcionesEntregaHttpTests.cs#L27) |
| CU-04 | P0 | Recibir mercancía y confirmar su entrada al inventario | INTEGRACION | 95 aceptadas de 100; confirmación repetida/concurrente y fallo atómico sin entrada incompleta. | [RecepcionesHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionesHttpTests.cs#L33) |
| CU-05 | P1 | Registrar el resultado de la aceptación técnica | INTEGRACION | Rechaza confirmar sin dictamen/evidencia; acepta con evidencia y actor. | [RecepcionesHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionesHttpTests.cs#L33) |
| CU-06 | P0 | Validar la recepción | INTEGRACION | Cinco rechazadas no aumentan el inventario; motivo y disposición persistidos. | [ExcepcionesEntregaHttpTests](../TAIH_Almacen.Api.Test/Integracion/ExcepcionesEntregaHttpTests.cs#L27) |
| CU-07 | C | Recibir bienes por donación canje o transferencia | INTEGRACION | Origen, revisión documental, donación/canje y traslado idempotente. | [OrigenRecepcionHttpTests](../TAIH_Almacen.Api.Test/Integracion/OrigenRecepcionHttpTests.cs#L31) |
| CU-08 | P1 | Reubicar existencias | LOCAL | Conserva lote y total; permiso y reintento comprobados. | [ReubicacionHttpTests](../TAIH_Almacen.Api.Test/Integracion/ReubicacionHttpTests.cs#L35) |
| CU-09 | P1 | Registrar condiciones de resguardo | INTEGRACION | Incidencia identifica zona, intervalo, responsable y lote afectado. | [InspeccionHttpTests](../TAIH_Almacen.Api.Test/Integracion/InspeccionHttpTests.cs#L33) |
| CU-10 | P0 | Poner existencias en cuarentena | INTEGRACION | Cuarentena posterior a reserva impide despacho y conserva saldo físico. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L223) |
| CU-11 | P0 | Detectar próximos vencimientos y bloquear vencidos | LOCAL | Vencido bloqueado aun sin alerta; otra prueba ejecuta vigilancia automática. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L235) |
| CU-12 | P0 | Seleccionar existencias por rotación | LOCAL | FEFO, vida útil mínima y excepciones con permiso y evidencia. | [RotacionHttpTests](../TAIH_Almacen.Api.Test/Integracion/RotacionHttpTests.cs#L34) |
| CU-13 | C | Gestionar redistribución o canje por caducidad | INTEGRACION | Salida y reposición separadas; material vencido sigue no surtible; rechazos y reintentos. | [TramitesCaducidadHttpTests](../TAIH_Almacen.Api.Test/Integracion/TramitesCaducidadHttpTests.cs#L32) |
| CU-14 | P0 | Recibir y validar una solicitud de insumos | INTEGRACION | 201/200 con mismo ID; validación de cantidades/claves; solicitud no es despacho. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345) |
| CU-15 | P0 | Evaluar y autorizar una solicitud | PARCIAL | 8 de 10, motivo y separación de funciones; rechazo/devolución también probados. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L23) |
| CU-16 | P0 | Reservar existencias por solicitud | INTEGRACION | Reservas concurrentes limitadas al saldo; no alteran físico; fecha y elegibilidad. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345) |
| CU-17 | P0 | Surtir parcialmente y gestionar el faltante | INTEGRACION | Dos entregas conservan comprobantes y completan pendiente; cierre con motivo probado en suite. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54) |
| CU-18 | C | Gestionar la sustitución autorizada de un insumo | INTEGRACION | Conformidad y dictamen; comprobante con ambas claves; no descuenta original ficticio. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L211) |
| CU-19 | P0 | Confirmar salida y generar comprobante | INTEGRACION | Salida parcial, pendiente, dos comprobantes y reintentos sin doble descuento. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54) |
| CU-20 | P0 | Revalidar o liberar una reserva por cambios en la solicitud | INTEGRACION | Libera máximo cuatro tras despachar seis; otra prueba revalida caducidad al reprogramar. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L82) |
| CU-21 | P1 | Consultar seguimiento de solicitudes en Almacén | LOCAL | Distingue solicitada, aprobada, entregada, cancelada y pendiente; ámbito protegido. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54) |
| CU-22 | P1 | Priorizar el reparto de existencias escasas | LOCAL | Prioridad y antigüedad respetan autorizado y saldo total. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L113) |
| CU-23 | P0 | Registrar y resolver una devolución interna | LOCAL | No excede entregado ni reintegra material no apto; reintento devuelve original. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L130) |
| CU-24 | C | Despachar una transferencia entre almacenes | PARCIAL | Origen descuenta una vez; destino no aumenta antes de aceptar; outbox único. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L169) |
| CU-25 | C | Recibir y conciliar una transferencia | PARCIAL | 20 enviadas, 18 aceptadas; una entrada y evento de diferencia, incluso CU-04/CU-25 simultáneos. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L30) |
| CU-26 | P0 | Planificar y abrir un inventario físico | LOCAL | Foto y corte estables; movimientos posteriores trazados. | [InventarioFisicoHttpTests](../TAIH_Almacen.Api.Test/Integracion/InventarioFisicoHttpTests.cs#L31) |
| CU-27 | P0 | Capturar conteo por ubicación lote o serie | LOCAL | Conteo, serie, cero e inesperado no modifican saldo operativo. | [CapturaFisicaHttpTests](../TAIH_Almacen.Api.Test/Integracion/CapturaFisicaHttpTests.cs#L31) |
| CU-28 | P0 | Investigar diferencias y registrar reconteo | LOCAL | Segundo contador independiente; original conservado; movimientos conciliados. | [InvestigacionConteoHttpTests](../TAIH_Almacen.Api.Test/Integracion/InvestigacionConteoHttpTests.cs#L32) |
| CU-29 | P0 | Autorizar ajustes y cerrar el inventario | INTEGRACION | 30 a 28 genera ajuste de dos; cierre atómico e idempotente; bloquea conflictos. | [CierreInventarioHttpTests](../TAIH_Almacen.Api.Test/Integracion/CierreInventarioHttpTests.cs#L108) |
| CU-30 | P0 | Reportar mermas y pérdidas | INTEGRACION | Merma y conteo producen una sola afectación final. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L271) |
| CU-31 | P0 | Autorizar baja y registrar disposición final | LOCAL | Una baja; aprobación y disposición separadas con evidencias; exige otro actor. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L647) |
| CU-32 | P1 | Rastrear y retirar un lote distribuido | PARCIAL | Distingue por destino localizado, usado, recuperado y pendiente; bloqueo persistente. | [CoberturaFlujosPendientesTests](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L305) |
| CU-33 | P0 | Detectar desabasto y proponer reposición | LOCAL | Esperado reduce propuesta según política sin aumentar saldo surtible; no duplica alerta. | [DesabastoTests](../TAIH_Almacen.Api.Test/Integracion/DesabastoTests.cs#L21) |
| CU-34 | P1 | Solicitar y dar seguimiento al reabasto | INTEGRACION | Folio, respuesta, entradas parciales y cierre trazados; aprobación no crea stock. | [SeguimientoReabastoTests](../TAIH_Almacen.Api.Test/Integracion/SeguimientoReabastoTests.cs#L23) |
| CU-35 | P0 | Consultar inventario disponible y físico | LOCAL | 20 físicas menos 4 reservadas y 3 bloqueadas = 13 libres; pruebas HTTP de réplica y ámbito adicionales. | [ExistenciaTests](../TAIH_Almacen.Api.Test/Unitarias/ExistenciaTests.cs#L12) |
| CU-36 | P0 | Consultar kárdex y comprobantes | LOCAL | Apertura, salidas y compensación cuadran con saldo y comprobantes. | [AperturaKardexTests](../TAIH_Almacen.Api.Test/Integracion/AperturaKardexTests.cs#L23) |
| CU-37 | P1 | Publicar y dar seguimiento a alertas operativas | INTEGRACION | Incidencia única, acuse, resolución, escalamiento y canal fallido probados. | [AlertasOperativasTests](../TAIH_Almacen.Api.Test/Integracion/AlertasOperativasTests.cs#L31) |
| CU-38 | P0 | Surtir por empaque desde Almacén hacia Farmacia | INTEGRACION | Dos cajas de 100 se registran como 200 piezas y un solo descuento/comprobante. | [RecepcionSurtimientoHttpTests](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345) |
| CU-39 | P0 | Consultar bitácora y evidencias | LOCAL | Actor solicitante/aprobador y fechas trazados; escritor no puede editar bitácora. | [BitacoraTests](../TAIH_Almacen.Api.Test/Integracion/BitacoraTests.cs#L21) |
| CU-40 | P0 | Cargar y conciliar saldos iniciales | LOCAL | Importación conciliada idempotente; duplicados y diferencias rechazan confirmación. | [AperturaKardexTests](../TAIH_Almacen.Api.Test/Integracion/AperturaKardexTests.cs#L23) |
| CU-41 | P0 | Operar en contingencia y regularizar registros | LOCAL | Folio conciliado una vez; fecha física distinta de captura; conflictos conservan saldo. | [ContingenciaTests](../TAIH_Almacen.Api.Test/Integracion/ContingenciaTests.cs#L20) |
| CU-42 | P1 | Supervisar y reprocesar integraciones | INTEGRACION | Acuse perdido, incorrecto, rechazo y reproceso concurrente: destino simulado aplica una vez. | [CapacidadIntegracionesTests](../TAIH_Almacen.Api.Test/Integracion/CapacidadIntegracionesTests.cs#L120) |
| CU-43 | P0 | Restaurar el servicio y conciliar después del incidente | LOCAL | Ensayo hasta 026: datos y permisos críticos preservados; inconsistencias de equipos bloquean reapertura; hash, saldos, folios y RPO/RTO comprobados. | [probar_recuperacion_aislada](../scripts/probar_recuperacion_aislada.py) |
| CU-44 | P0 | Incorporar demanda histórica a la planeación de insumos | INTEGRACION | Totales coherentes; categoría pendiente conservada y versiones publicadas. | [DemandaHistoricaTests](../TAIH_Almacen.Api.Test/Integracion/DemandaHistoricaTests.cs#L21) |
| CU-45 | P0 | Configurar el consumo previsto por tipo de atención | INTEGRACION | Ficha incompleta no se aprueba; versiones por vigencia reproducibles. | [FichasConsumoTests](../TAIH_Almacen.Api.Test/Integracion/FichasConsumoTests.cs#L21) |
| CU-46 | P0 | Estimar capacidad de atención respaldada por existencias | LOCAL | 80/2 y 30/1 limitan a 30; separa contingencia, compromisos y falta de ficha. | [CapacidadIntegracionesTests](../TAIH_Almacen.Api.Test/Integracion/CapacidadIntegracionesTests.cs#L23) |
| CU-47 | P0 | Alertar a los servicios sobre déficit de capacidad | INTEGRACION | Demanda 45 frente a capacidad 30: brecha 15; destinos y escalamiento sin acuse. | [DeficitCapacidadTests](../TAIH_Almacen.Api.Test/Integracion/DeficitCapacidadTests.cs#L26) |
| CU-48 | P0 | Publicar disponibilidad de insumos para los servicios | INTEGRACION | Cobertura, limitante y actualización cambian con saldo; protege ámbito. | [DisponibilidadServicioTests](../TAIH_Almacen.Api.Test/Integracion/DisponibilidadServicioTests.cs#L27) |
| CU-49 | P1 | Consultar cobertura y consumo por grupo de demanda | LOCAL | 70/20/10 porcentual; consumo real atribuido separado del estimado o no disponible. | [DemandaHistoricaTests](../TAIH_Almacen.Api.Test/Integracion/DemandaHistoricaTests.cs#L21) |

## Contraste detallado por ficha

### CU-01 Administrar el catálogo de insumos

**Criterio del catálogo:** Una clave inactiva sigue disponible en consultas históricas y ya no puede agregarse a una solicitud nueva.

**Evidencia:** Clave inactiva rechazada en solicitud nueva; histórico conservado. [Implementación](../TAIH_Almacen.Api/Controllers/CatalogoInsumosController.cs); [Cu01ClaveInactivaPermaneceEnHistoricoPeroNoAdmiteNuevaSolicitud](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L185).

**Pendiente o límite:** No hay alta/edición/desactivación de insumos por API. El test inactiva por SQL; no certifica administración del catálogo.

### CU-02 Configurar ubicaciones de almacenamiento

**Criterio del catálogo:** Una ubicación con saldo no puede desactivarse sin resolver existencias y tareas abiertas.

**Evidencia:** Estado, saldo, tareas abiertas, capacidad, perfiles y concurrencia tienen pruebas específicas. [Implementación](../TAIH_Almacen.Api/Controllers/UbicacionesController.cs); [Cu02UbicacionVaciaSeInactivaSinBorrarHistoricoYReintentoNoDuplicaAuditoria](../TAIH_Almacen.Api.Test/Integracion/EstadoUbicacionesHttpTests.cs#L27).

**Pendiente o límite:** También se revisaron CapacidadUbicacionesHttpTests y el resto de EstadoUbicacionesHttpTests. Definir zonas y capacidades reales.

### CU-03 Monitorear entregas previstas

**Criterio del catálogo:** El seguimiento muestra la fecha prevista y el saldo pendiente por partida. Reimportar el mismo identificador conserva un solo folio.

**Evidencia:** Fecha y pendientes; reimportación y excepciones conservan referencia y un folio. [Implementación](../TAIH_Almacen.Api/Controllers/EntregasPrevistasController.cs); [AclaracionConservaPedidoYPermiteConfirmar95UnaVezCon5Pendientes](../TAIH_Almacen.Api.Test/Integracion/ExcepcionesEntregaHttpTests.cs#L27).

**Pendiente o límite:** Probar importación y documentos con Compras/Abasto reales.

### CU-04 Recibir mercancía y confirmar su entrada al inventario

**Criterio del catálogo:** Sólo las unidades aceptadas y confirmadas aumentan el saldo. Repetir la confirmación devuelve el mismo folio y mantiene una sola entrada.

**Evidencia:** 95 aceptadas de 100; confirmación repetida/concurrente y fallo atómico sin entrada incompleta. [Implementación](../TAIH_Almacen.Api/Controllers/RecepcionesController.cs); [ValidaYConfirmaUnaSolaVezContraInventarioV2](../TAIH_Almacen.Api.Test/Integracion/RecepcionesHttpTests.cs#L33).

**Pendiente o límite:** Validar documentos de origen, comunicación y permisos del ambiente compartido.

### CU-05 Registrar el resultado de la aceptación técnica

**Criterio del catálogo:** Una partida marcada para aceptación técnica queda excluida de confirmación disponible mientras falte la evidencia exigida.

**Evidencia:** Rechaza confirmar sin dictamen/evidencia; acepta con evidencia y actor. [Implementación](../TAIH_Almacen.Api/Controllers/RecepcionesController.cs); [ValidaYConfirmaUnaSolaVezContraInventarioV2](../TAIH_Almacen.Api.Test/Integracion/RecepcionesHttpTests.cs#L33).

**Pendiente o límite:** Definir validador real y evidencias exigibles. El recorrido guiado probado no cubrió visualmente esta variante de recepción.

### CU-06 Validar la recepción

**Criterio del catálogo:** La validación identifica las cantidades que pueden confirmarse en CU-04. Si se rechazan cinco piezas, ninguna aumenta el inventario disponible.

**Evidencia:** Cinco rechazadas no aumentan el inventario; motivo y disposición persistidos. [Implementación](../TAIH_Almacen.Api/Controllers/RecepcionesController.cs); [AclaracionConservaPedidoYPermiteConfirmar95UnaVezCon5Pendientes](../TAIH_Almacen.Api.Test/Integracion/ExcepcionesEntregaHttpTests.cs#L27).

**Pendiente o límite:** Probar notificación al responsable y procedimiento físico con el origen.

### CU-07 Recibir bienes por donación canje o transferencia

**Criterio del catálogo:** Cada unidad recibida conserva origen identificable. Una transferencia importada dos veces acredita una única vez.

**Evidencia:** Origen, revisión documental, donación/canje y traslado idempotente. [Implementación](../TAIH_Almacen.Api/Controllers/OrigenesRecepcionController.cs); [DonacionYCanjeExigenOrigenAutorizadoYAcreditanUnaVez](../TAIH_Almacen.Api.Test/Integracion/OrigenRecepcionHttpTests.cs#L31).

**Pendiente o límite:** Caso condicionado: confirmar si se activa y con qué documentos/contrapartes.

### CU-08 Reubicar existencias

**Criterio del catálogo:** La reubicación conserva la cantidad total y el lote. El origen y el destino muestran saldos coherentes.

**Evidencia:** Conserva lote y total; permiso y reintento comprobados. [Implementación](../TAIH_Almacen.Api/Controllers/ReubicacionesController.cs); [ReubicaSoloConPermisoYConservaSaldoYLoteAlReintentar](../TAIH_Almacen.Api.Test/Integracion/ReubicacionHttpTests.cs#L35).

**Pendiente o límite:** Validar recorrido físico y perfiles reales; el test no equivale a capacitación del operador.

### CU-09 Registrar condiciones de resguardo

**Criterio del catálogo:** Una lectura fuera de rango identifica zona, intervalo, responsable y productos potencialmente afectados.

**Evidencia:** Incidencia identifica zona, intervalo, responsable y lote afectado. [Implementación](../TAIH_Almacen.Api/Controllers/InspeccionesResguardoController.cs); [InspeccionFueraDeRangoQuedaDisponibleEnReplica](../TAIH_Almacen.Api.Test/Integracion/InspeccionHttpTests.cs#L33).

**Pendiente o límite:** Configurar programa, rangos, evidencia y escalamiento real de guardia.

### CU-10 Poner existencias en cuarentena

**Criterio del catálogo:** Un lote bloqueado después de reservarse no puede despacharse, incluso con una orden ya preparada.

**Evidencia:** Cuarentena posterior a reserva impide despacho y conserva saldo físico. [Implementación](../TAIH_Almacen.Api/Controllers/CuarentenasController.cs); [Cu10CuarentenaPosteriorAReservaImpideDespachoPorHttp](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L223).

**Pendiente o límite:** Acordar envío de evidencia y recepción del dictamen de Farmacia; CU-53 pertenece a Farmacia.

### CU-11 Detectar próximos vencimientos y bloquear vencidos

**Criterio del catálogo:** Aunque falle la alerta programada, el despacho de un lote vencido se rechaza.

**Evidencia:** Vencido bloqueado aun sin alerta; otra prueba ejecuta vigilancia automática. [Implementación](../TAIH_Almacen.Api/Controllers/CaducidadesController.cs); [Cu11LoteVencidoImpideDespachoAunqueNoSeEjecuteLaAlerta](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L235).

**Pendiente o límite:** Confirmar zona horaria, ventanas y responsables operativos en servidor.

### CU-12 Seleccionar existencias por rotación

**Criterio del catálogo:** Con dos lotes elegibles elige el de vencimiento más cercano. Excluye vencidos, bloqueados y saldos ya reservados.

**Evidencia:** FEFO, vida útil mínima y excepciones con permiso y evidencia. [Implementación](../TAIH_Almacen.Api/Controllers/RotacionController.cs); [SeleccionYExcepcionRespetanElegibilidad](../TAIH_Almacen.Api.Test/Integracion/RotacionHttpTests.cs#L34).

**Pendiente o límite:** Acordar reglas PEPS/FEFO y vida útil por destino para el catálogo real.

### CU-13 Gestionar redistribución o canje por caducidad

**Criterio del catálogo:** El canje y su reposición generan movimientos separados con referencias. El material caducado no regresa a saldo surtible.

**Evidencia:** Salida y reposición separadas; material vencido sigue no surtible; rechazos y reintentos. [Implementación](../TAIH_Almacen.Api/Controllers/TramitesCaducidadController.cs); [CanjeYRedistribucionConservanReferenciasYSaldosAlReintentar](../TAIH_Almacen.Api.Test/Integracion/TramitesCaducidadHttpTests.cs#L32).

**Pendiente o límite:** Condicionado: activar con Abasto/proveedor y reglas de canje reales.

### CU-14 Recibir y validar una solicitud de insumos

**Criterio del catálogo:** Enviar dos veces el mismo borrador produce un folio. El envío por sí mismo no genera una salida.

**Evidencia:** 201/200 con mismo ID; validación de cantidades/claves; solicitud no es despacho. [Implementación](../TAIH_Almacen.Api/Controllers/SolicitudesInsumosController.cs); [ReservasCompitenPorSaldoYFarmaciaRecibeComprobantePorEmpaque](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345).

**Pendiente o límite:** Ensayar llamadas y reintentos desde los módulos reales con sus áreas y tokens.

### CU-15 Evaluar y autorizar una solicitud

**Criterio del catálogo:** Se puede aprobar 8 de 10 y consultar el motivo por las 2 restantes. La aprobación nunca aumenta lo solicitado.

**Evidencia:** 8 de 10, motivo y separación de funciones; rechazo/devolución también probados. [Implementación](../TAIH_Almacen.Api/Controllers/EvaluacionesSolicitudesController.cs); [Cu15AutorizaOchoDeDiezPersisteMotivoYRechazaAutoaprobacion](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L23).

**Pendiente o límite:** La devolución usa RECHAZADA y borrador nuevo; no hallé prueba/regla explícita de suplencia. Acordar ese comportamiento y cubrirlo; no falta la autorización principal.

### CU-16 Reservar existencias por solicitud

**Criterio del catálogo:** Con 20 hojas de bisturí y una reserva de 8, quedan 12 libres y 8 reservadas, con 20 físicas hasta el despacho. Las reservas concurrentes nunca superan el saldo elegible.

**Evidencia:** Reservas concurrentes limitadas al saldo; no alteran físico; fecha y elegibilidad. [Implementación](../TAIH_Almacen.Api/Controllers/ReservasSolicitudesController.cs); [ReservasCompitenPorSaldoYFarmaciaRecibeComprobantePorEmpaque](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345).

**Pendiente o límite:** Probar programación/avisos con Quirófano y demás áreas, sin atribuirles reservas duplicadas.

### CU-17 Surtir parcialmente y gestionar el faltante

**Criterio del catálogo:** De 10 aprobadas y 6 despachadas quedan 4 pendientes. Surtir las 4 después conserva los dos comprobantes.

**Evidencia:** Dos entregas conservan comprobantes y completan pendiente; cierre con motivo probado en suite. [Implementación](../TAIH_Almacen.Api/Controllers/FaltantesSolicitudesController.cs); [Cu17Y21DosEntregasConservanComprobantesAcusesYPendientePorArea](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54).

**Pendiente o límite:** Verificar que el consumidor refleje entregas, acuses y cierre de remanente.

### CU-18 Gestionar la sustitución autorizada de un insumo

**Criterio del catálogo:** El comprobante identifica el material realmente entregado. La clave original no registra un consumo ficticio.

**Evidencia:** Conformidad y dictamen; comprobante con ambas claves; no descuenta original ficticio. [Implementación](../TAIH_Almacen.Api/Controllers/SustitucionesController.cs); [SustitucionRequiereDictamenYDespachaUnaVezConComprobanteOriginal](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L211).

**Pendiente o límite:** Condicionado: cargar equivalencias autorizadas y probar conformidad de contraparte; propuesta actual toma una sola existencia y no reserva sustituto anticipadamente.

### CU-19 Confirmar salida y generar comprobante

**Criterio del catálogo:** Si se piden 10 hojas de bisturí y se despachan 8, el folio muestra 8 despachadas y 2 pendientes. Repetir la confirmación devuelve el folio original y conserva un solo descuento.

**Evidencia:** Salida parcial, pendiente, dos comprobantes y reintentos sin doble descuento. [Implementación](../TAIH_Almacen.Api/Controllers/SalidasSolicitudesController.cs); [Cu17Y21DosEntregasConservanComprobantesAcusesYPendientePorArea](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54).

**Pendiente o límite:** Contrastar comprobante y recepción desde la contraparte desplegada.

### CU-20 Revalidar o liberar una reserva por cambios en la solicitud

**Criterio del catálogo:** Con 10 aprobadas y 6 despachadas, la cancelación libera como máximo las 4 restantes y conserva la salida de las 6.

**Evidencia:** Libera máximo cuatro tras despachar seis; otra prueba revalida caducidad al reprogramar. [Implementación](../TAIH_Almacen.Api/Controllers/CambiosReservasController.cs); [Cu20CancelarTrasDespacharSeisLiberaSoloCuatroYConservaSalida](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L82).

**Pendiente o límite:** Probar cambio/cancelación recibido del módulo solicitante con su folio original.

### CU-21 Consultar seguimiento de solicitudes en Almacén

**Criterio del catálogo:** Una misma solicitud permite distinguir cantidad solicitada, aprobada, entregada, cancelada y pendiente.

**Evidencia:** Distingue solicitada, aprobada, entregada, cancelada y pendiente; ámbito protegido. [Implementación](../TAIH_Almacen.Api/Controllers/SeguimientoSolicitudesController.cs); [Cu17Y21DosEntregasConservanComprobantesAcusesYPendientePorArea](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L54).

**Pendiente o límite:** Bandejas y descarga tienen pruebas adicionales; verificar experiencia de cada cuenta real.

### CU-22 Priorizar el reparto de existencias escasas

**Criterio del catálogo:** Cada asignación respeta la cantidad autorizada y la suma de todas respeta el saldo elegible.

**Evidencia:** Prioridad y antigüedad respetan autorizado y saldo total. [Implementación](../TAIH_Almacen.Api/Controllers/RepartoExistenciasController.cs); [Cu22RepartePorUrgenciaYAntiguedadSinSuperarAutorizadoNiSaldo](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L113).

**Pendiente o límite:** Jefatura debe aprobar reglas de desempate y justificación para operación.

### CU-23 Registrar y resolver una devolución interna

**Criterio del catálogo:** Lo devuelto acumulado no excede lo entregado. Un lote no apto jamás repone saldo disponible.

**Evidencia:** No excede entregado ni reintegra material no apto; reintento devuelve original. [Implementación](../TAIH_Almacen.Api/Controllers/DevolucionesInternasController.cs); [Cu23ReintegroCuarentenaYMermaRespetanLoEntregadoYNoReintegranMaterialAbierto](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L130).

**Pendiente o límite:** Referencia e inspección se conservan en bitácora. No confundir consumibles con préstamos de equipo.

### CU-24 Despachar una transferencia entre almacenes

**Criterio del catálogo:** El origen descuenta una vez y el destino todavía no aumenta su saldo disponible.

**Evidencia:** Origen descuenta una vez; destino no aumenta antes de aceptar; outbox único. [Implementación](../TAIH_Almacen.Api/Controllers/TransferenciasInternasController.cs); [Cu24TransferenciaDescuentaOrigenUnaVezYNoAcreditaDestinoAntesDeRecibir](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L169).

**Pendiente o límite:** Faltan recorrido con receptor, cancelación/pérdida en tránsito y entrega automática de esos eventos; existe reproceso manual genérico.

### CU-25 Recibir y conciliar una transferencia

**Criterio del catálogo:** Con 20 despachadas y 18 aceptadas, el destino recibe 18 y queda una diferencia abierta de 2.

**Evidencia:** 20 enviadas, 18 aceptadas; una entrada y evento de diferencia, incluso CU-04/CU-25 simultáneos. [Implementación](../TAIH_Almacen.Api/Controllers/RecepcionesController.cs); [AmbosCaminosCompartenEntradaInclusoSimultaneosYPermitenSurtir](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L30).

**Pendiente o límite:** Acordar e implementar/verificar cierre de diferencia con origen y tratamiento de no aceptadas. No falta la entrada ni su idempotencia.

### CU-26 Planificar y abrir un inventario físico

**Criterio del catálogo:** El conteo queda asociado al saldo en un momento preciso y permite identificar movimientos posteriores.

**Evidencia:** Foto y corte estables; movimientos posteriores trazados. [Implementación](../TAIH_Almacen.Api/Controllers/InventariosFisicosController.cs); [AperturaConservaFotoYCorteMientrasElSaldoSigueOperando](../TAIH_Almacen.Api.Test/Integracion/InventarioFisicoHttpTests.cs#L31).

**Pendiente o límite:** El control permite continuar operación y concilia después; acordar si la unidad exige congelamiento físico.

### CU-27 Capturar conteo por ubicación lote o serie

**Criterio del catálogo:** Registrar un conteo permite comparar cantidades, pero no altera el saldo operativo por sí solo.

**Evidencia:** Conteo, serie, cero e inesperado no modifican saldo operativo. [Implementación](../TAIH_Almacen.Api/Controllers/CapturasFisicasController.cs); [CuentaSinAjustarSaldoYConservaIncidenciasSeriesYCero](../TAIH_Almacen.Api.Test/Integracion/CapturaFisicaHttpTests.cs#L31).

**Pendiente o límite:** Verificar captura en campo y procedimiento de zonas incompletas.

### CU-28 Investigar diferencias y registrar reconteo

**Criterio del catálogo:** El reconteo no sustituye ni elimina el conteo original. La variación queda trazada hasta su resolución.

**Evidencia:** Segundo contador independiente; original conservado; movimientos conciliados. [Implementación](../TAIH_Almacen.Api/Controllers/InvestigacionesConteoController.cs); [ReconteoIndependienteConciliaMovimientosYConservaElOriginal](../TAIH_Almacen.Api.Test/Integracion/InvestigacionConteoHttpTests.cs#L32).

**Pendiente o límite:** Confirmar responsables y documentos de investigación de la unidad.

### CU-29 Autorizar ajustes y cerrar el inventario

**Criterio del catálogo:** Con saldo conciliado de 30 y resultado de 28, el ajuste aprobado registra una salida de 2 con referencia al conteo.

**Evidencia:** 30 a 28 genera ajuste de dos; cierre atómico e idempotente; bloquea conflictos. [Implementación](../TAIH_Almacen.Api/Controllers/CierresInventarioController.cs); [AjusteDeDosYCierreSonAtomicosYNoSeDuplican](../TAIH_Almacen.Api.Test/Integracion/CierreInventarioHttpTests.cs#L108).

**Pendiente o límite:** Probar envío/recepción del acta al destinatario acordado; está registrada localmente.

### CU-30 Reportar mermas y pérdidas

**Criterio del catálogo:** Una pérdida de 3 piezas por conteo genera una sola afectación final aunque también exista un expediente de merma.

**Evidencia:** Merma y conteo producen una sola afectación final. [Implementación](../TAIH_Almacen.Api/Controllers/MermasController.cs); [Cu30MermaVinculadaAlConteoNoDuplicaElAjusteFinal](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L271).

**Pendiente o límite:** Validar expediente y destinatario del dictamen institucional.

### CU-31 Autorizar baja y registrar disposición final

**Criterio del catálogo:** Una baja aprobada se registra una vez. El expediente muestra por separado aprobación y entrega para disposición.

**Evidencia:** Una baja; aprobación y disposición separadas con evidencias; exige otro actor. [Implementación](../TAIH_Almacen.Api/Controllers/ResolucionesMermasController.cs); [MermaRetenidaExigeOtroAutorizadorYUnaSolaBajaAntesDeDisponer](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L647).

**Pendiente o límite:** Confirmar autorizadores y constancias de disposición reales.

### CU-32 Rastrear y retirar un lote distribuido

**Criterio del catálogo:** El informe distingue localizado, recuperado y pendiente por destino. El cierre exige responsable y evidencia según protocolo.

**Evidencia:** Distingue por destino localizado, usado, recuperado y pendiente; bloqueo persistente. [Implementación](../TAIH_Almacen.Api/Controllers/RetirosLotesController.cs); [Cu32RetiroDistingueDestinosLocalizadoUtilizadoRecuperadoYPendiente](../TAIH_Almacen.Api.Test/Integracion/CoberturaFlujosPendientesTests.cs#L305).

**Pendiente o límite:** No está demostrado el envío automático del retiro ni su escalamiento a áreas sin respuesta; trabajador automático actual selecciona ALERTA_OPERATIVA.

### CU-33 Detectar desabasto y proponer reposición

**Criterio del catálogo:** El reporte separa lo disponible de lo esperado. Una orden pendiente reduce la propuesta si la política la contempla, sin sumar saldo surtible.

**Evidencia:** Esperado reduce propuesta según política sin aumentar saldo surtible; no duplica alerta. [Implementación](../TAIH_Almacen.Api/Controllers/ReabastoController.cs); [ReabastoSeparaPedidosDeSaldoYConservaUnaPropuestaVigente](../TAIH_Almacen.Api.Test/Integracion/DesabastoTests.cs#L21).

**Pendiente o límite:** Confirmar umbrales/demanda reales. Administración versionada de mínimos/máximos es CU-50, pendiente de decisión.

### CU-34 Solicitar y dar seguimiento al reabasto

**Criterio del catálogo:** El folio de reabasto queda vinculado con las entradas que lo satisfacen. La aprobación de compra no altera stock.

**Evidencia:** Folio, respuesta, entradas parciales y cierre trazados; aprobación no crea stock. [Implementación](../TAIH_Almacen.Api/Controllers/SolicitudesReabastoController.cs); [SolicitudIdempotenteEscalaFaltantesYSeCierraConLasEntradasDeCu04](../TAIH_Almacen.Api.Test/Integracion/SeguimientoReabastoTests.cs#L23).

**Pendiente o límite:** Completar conexión y acuses con Compras/Abasto; prueba actual usa respuesta controlada.

### CU-35 Consultar inventario disponible y físico

**Criterio del catálogo:** Un inventario de 20 con 4 reservadas y 3 bloqueadas en conjuntos disjuntos muestra 13 unidades libres.

**Evidencia:** 20 físicas menos 4 reservadas y 3 bloqueadas = 13 libres; pruebas HTTP de réplica y ámbito adicionales. [Implementación](../TAIH_Almacen.Api/Controllers/InventarioController.cs); [LibreDescuentaReservadasYNoSurtibles](../TAIH_Almacen.Api.Test/Unitarias/ExistenciaTests.cs#L12).

**Pendiente o límite:** Carga y validación de existencias reales pendiente; no es una carencia del cálculo.

### CU-36 Consultar kárdex y comprobantes

**Criterio del catálogo:** El saldo inicial más entradas menos salidas, con ajustes según signo, coincide con el saldo final al corte.

**Evidencia:** Apertura, salidas y compensación cuadran con saldo y comprobantes. [Implementación](../TAIH_Almacen.Api/Controllers/KardexController.cs); [AperturaConciliadaSeAcreditaUnaVezYSuComprobanteExplicaElSaldo](../TAIH_Almacen.Api.Test/Integracion/AperturaKardexTests.cs#L23).

**Pendiente o límite:** Validar cortes y acceso de Finanzas/Auditoría con identidades reales.

### CU-37 Publicar y dar seguimiento a alertas operativas

**Criterio del catálogo:** Una misma incidencia abierta produce una alerta operativa. Un canal caído no elimina la alerta visible en el sistema.

**Evidencia:** Incidencia única, acuse, resolución, escalamiento y canal fallido probados. [Implementación](../TAIH_Almacen.Api/Controllers/AlertasController.cs); [IncidenciaDuplicadaConservaUnaAlertaEscalaYReintentaHastaEntregar](../TAIH_Almacen.Api.Test/Integracion/AlertasOperativasTests.cs#L31).

**Pendiente o límite:** Configurar webhook/guardia y probar entrega real; el destino de la prueba es simulado.

### CU-38 Surtir por empaque desde Almacén hacia Farmacia

**Criterio del catálogo:** Al enviar 2 cajas de 100 jeringas, el comprobante muestra 2 cajas equivalentes a 200 piezas. El saldo de Almacén disminuye una sola vez en 200 piezas.

**Evidencia:** Dos cajas de 100 se registran como 200 piezas y un solo descuento/comprobante. [Implementación](../TAIH_Almacen.Api/Controllers/SalidasSolicitudesController.cs); [ReservasCompitenPorSaldoYFarmaciaRecibeComprobantePorEmpaque](../TAIH_Almacen.Api.Test/Integracion/RecepcionSurtimientoHttpTests.cs#L345).

**Pendiente o límite:** Validar claves/presentaciones y consumo del comprobante desde Farmacia real.

### CU-39 Consultar bitácora y evidencias

**Criterio del catálogo:** Un ajuste puede atribuirse a quien lo solicitó y a quien lo aprobó. Los usuarios operativos no pueden modificar la bitácora.

**Evidencia:** Actor solicitante/aprobador y fechas trazados; escritor no puede editar bitácora. [Implementación](../TAIH_Almacen.Api/Controllers/BitacoraController.cs); [ReconstruyeAjustePorActorYFechaYConservaLaEvidenciaOriginal](../TAIH_Almacen.Api.Test/Integracion/BitacoraTests.cs#L21).

**Pendiente o límite:** Definir conservación de adjuntos, retención y cuenta real de auditoría.

### CU-40 Cargar y conciliar saldos iniciales

**Criterio del catálogo:** La misma importación confirmada no acredita saldos dos veces y los totales cuadran con el acta de apertura.

**Evidencia:** Importación conciliada idempotente; duplicados y diferencias rechazan confirmación. [Implementación](../TAIH_Almacen.Api/Controllers/AperturasController.cs); [AperturaConciliadaSeAcreditaUnaVezYSuComprobanteExplicaElSaldo](../TAIH_Almacen.Api.Test/Integracion/AperturaKardexTests.cs#L23).

**Pendiente o límite:** Preparar acta, corte, catálogos y conteo reales antes de cargar producción.

### CU-41 Operar en contingencia y regularizar registros

**Criterio del catálogo:** El folio de contingencia queda conciliado una sola vez y conserva la fecha física además de la fecha de captura.

**Evidencia:** Folio conciliado una vez; fecha física distinta de captura; conflictos conservan saldo. [Implementación](../TAIH_Almacen.Api/Controllers/ContingenciasController.cs); [ConciliaRecepcionYSalidaUnaVezYEscalaDiferenciasSinAlterarSaldos](../TAIH_Almacen.Api.Test/Integracion/ContingenciaTests.cs#L20).

**Pendiente o límite:** Ensayar procedimiento en papel con el turno de guardia y corte real.

### CU-42 Supervisar y reprocesar integraciones

**Criterio del catálogo:** El reproceso nunca vuelve a contabilizar el movimiento local y genera una sola aplicación en el destino idempotente.

**Evidencia:** Acuse perdido, incorrecto, rechazo y reproceso concurrente: destino simulado aplica una vez. [Implementación](../TAIH_Almacen.Api/Controllers/IntegracionesController.cs); [ReprocesoEscalaRechazoYRecuperaAcuseConUnaSolaAplicacion](../TAIH_Almacen.Api.Test/Integracion/CapacidadIntegracionesTests.cs#L120).

**Pendiente o límite:** Probar con destinatarios institucionales desplegados; su idempotencia no se demuestra por la del simulador.

### CU-43 Restaurar el servicio y conciliar después del incidente

**Criterio del catálogo:** Una prueba de restauración demuestra consistencia y mide tiempos y pérdida frente a los objetivos acordados.

**Evidencia:** Ensayo aislado aprobado hasta 026 con hash, saldos, folios, reportes, préstamos, reservas, dictámenes, permisos críticos y medición RPO/RTO. Compara huellas y bloquea reapertura ante inconsistencias sintéticas. [Ensayo](../scripts/probar_recuperacion_aislada.py); [verificador](../infra/postgres/recuperacion/revisar.sql); [procedimiento y resultados](recuperacion-cu43.md).

**Pendiente o límite:** El criterio ya tiene evidencia local sobre el esquema actual. Falta validar respaldos, carga, objetivos y reapertura con TI en infraestructura real; los tiempos sintéticos no predicen recuperación de producción.

### CU-44 Incorporar demanda histórica a la planeación de insumos

**Criterio del catálogo:** La suma por categoría coincide con el total informado. Una condición pendiente no se clasifica como no derechohabiente.

**Evidencia:** Totales coherentes; categoría pendiente conservada y versiones publicadas. [Implementación](../TAIH_Almacen.Api/Controllers/DemandaController.cs); [PublicaUnaVersionYSeparaConsumosAtribuidosDeEstimaciones](../TAIH_Almacen.Api.Test/Integracion/DemandaHistoricaTests.cs#L21).

**Pendiente o límite:** Acordar denominadores, períodos y fuente de conteos con módulos productores.

### CU-45 Configurar el consumo previsto por tipo de atención

**Criterio del catálogo:** Un cálculo anterior puede reproducirse con la versión de consumo que usó. El cálculo identifica una ficha incompleta.

**Evidencia:** Ficha incompleta no se aprueba; versiones por vigencia reproducibles. [Implementación](../TAIH_Almacen.Api/Controllers/FichasConsumoController.cs); [ConservaVersionesClinicasYBloqueaLaAprobacionIncompleta](../TAIH_Almacen.Api.Test/Integracion/FichasConsumoTests.cs#L21).

**Pendiente o límite:** Obtener aprobación clínica y valores reales; las cifras de prueba son sintéticas.

### CU-46 Estimar capacidad de atención respaldada por existencias

**Criterio del catálogo:** Con 80 unidades útiles de A a 2 por atención y 30 de B a 1, el máximo por insumos es 30 atenciones antes de considerar otros recursos.

**Evidencia:** 80/2 y 30/1 limitan a 30; separa contingencia, compromisos y falta de ficha. [Implementación](../TAIH_Almacen.Api/Controllers/CapacidadController.cs); [CapacidadUsaElLimitanteYSeparaContingenciaYCompromisos](../TAIH_Almacen.Api.Test/Integracion/CapacidadIntegracionesTests.cs#L23).

**Pendiente o límite:** Representa capacidad por insumos, no capacidad hospitalaria total.

### CU-47 Alertar a los servicios sobre déficit de capacidad

**Criterio del catálogo:** Recalcular capacidad de 30 frente a demanda de 45 genera una alerta de 15 atenciones equivalentes. No modifica el estado de citas o episodios.

**Evidencia:** Demanda 45 frente a capacidad 30: brecha 15; destinos y escalamiento sin acuse. [Implementación](../TAIH_Almacen.Api/Controllers/DeficitController.cs); [AvisaLaBrechaDeUrgenciasUnaVezPorDestinoYEscalaSoloSinAcuse](../TAIH_Almacen.Api.Test/Integracion/DeficitCapacidadTests.cs#L26).

**Pendiente o límite:** Validar canales, responsables, incertidumbre y guardia reales; no decide citas ni traslados.

### CU-48 Publicar disponibilidad de insumos para los servicios

**Criterio del catálogo:** La interfaz entrega cobertura por insumos y fecha de actualización. Una falta de material no cambia la atención a rechazada.

**Evidencia:** Cobertura, limitante y actualización cambian con saldo; protege ámbito. [Implementación](../TAIH_Almacen.Api/Controllers/DisponibilidadController.cs); [ServicioConsultaSoloSuCoberturaYRecibeUnNuevoCorte](../TAIH_Almacen.Api.Test/Integracion/DisponibilidadServicioTests.cs#L27).

**Pendiente o límite:** Consumir interfaz desde servicios reales y verificar vigencia y permisos.

### CU-49 Consultar cobertura y consumo por grupo de demanda

**Criterio del catálogo:** Con 70, 20 y 10 registros sobre un total de 100, muestra 70 %, 20 % y 10 %. La distribución no modifica las prioridades clínicas.

**Evidencia:** 70/20/10 porcentual; consumo real atribuido separado del estimado o no disponible. [Implementación](../TAIH_Almacen.Api/Controllers/DemandaController.cs); [PublicaUnaVersionYSeparaConsumosAtribuidosDeEstimaciones](../TAIH_Almacen.Api.Test/Integracion/DemandaHistoricaTests.cs#L21).

**Pendiente o límite:** Datos por grupo dependen del productor y no alteran prioridades clínicas.

## Anexos que no deben sumarse como faltantes de los 49

| CU | Situación en el catálogo | Resultado de la revisión |
|---|---|---|
| CU-50 Mínimos y máximos | Pendiente de decisión | Hay políticas/umbrales usados por desabasto. No se certificó administración con historial y vigencia del umbral; no se incorpora como obligación activa sin decisión de alcance. |
| CU-51 Informes periódicos | Desarrollo tentativo | Existen consultas de inventario, kárdex, demanda y alertas; no equivalen a un planificador de informes periódicos reproducibles con destinatarios y reenvío. |
| CU-52 Apoyo interhospitalario | Pendiente de revisión | Las transferencias internas aportan parte del mecanismo; no certifican préstamo/reposición entre hospitales. |
| CU-53 Resolver cuarentena | Trasladado a Farmacia | Almacén bloquea y conserva evidencia. Hace falta acordar/probar la comunicación del dictamen con Farmacia; no debe contarse como una ficha de Almacén sin implementar. |

## Frontend y extensiones recientes

Los recorridos manuales realizados en esta sesión cubrieron existencias, recepción estándar, reserva/despacho, entregas/devoluciones parciales de equipo y resolución de reportes. También se observó el menú por permisos y un dictamen APTO de prueba. No se recorrieron visualmente las 49 fichas y varias funciones usan herramientas avanzadas.

Los préstamos domiciliarios de Trabajo Social y los reportes de Piso son extensiones de integración; no se crearon CU-54 en adelante ni se renumeraron las 49 fichas del catálogo. Las tres pruebas nuevas de revisión técnica están incluidas en las 114; no sustituyen el dictamen de cuarentena de Farmacia ni la aceptación técnica de mercancía de CU-05.

## Orden sugerido

1. Acordar dueño del catálogo y el comportamiento de corrección/suplencia de CU-15.
2. Completar cierre de transferencias y publicación/escalamiento de retiros con las contrapartes.
3. Ensayo de recuperación ampliado hasta 026 y aprobado; coordinar su validación operativa con TI.
4. Asignar permisos institucionales por responsable y validar SEG.
5. Ejecutar pruebas conjuntas con módulos desplegados, datos de integración y acuses conservados.
6. Revisar los condicionados CU-07, CU-13, CU-18, CU-24 y CU-25 y documentar si entran al piloto.

La auditoría inicial no modificó código funcional. El seguimiento de CU-43 amplió el ensayo y el verificador de recuperación. Ambos ensayos usan bases temporales; no escriben en hsp_almacen.
