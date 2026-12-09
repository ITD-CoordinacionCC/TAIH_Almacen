# Propuesta para revision: recepcion CU-04 y CU-06

Esta propuesta no se aplica automaticamente. Conserva las tablas existentes y requiere
acordar su semantica con el equipo antes de crear o ejecutar una migracion.

## Flujo

1. Capturar la recepcion y sus partidas en EN_VERIFICACION, vinculando la entrega prevista cuando exista. El registro no modifica existencias.
2. Validar cada partida: identificar cantidad aceptada, retenida y rechazada; documentar motivos, disposicion y evidencia. La suma debe coincidir con la cantidad recibida. La aceptacion tecnica requerida debe resolverse antes de liberar la partida.
3. Confirmar una operacion identificada de forma unica. En una sola transaccion, bloquear la recepcion y los saldos afectados, comprobar validacion, elegibilidad y ubicacion, registrar movimientos y aumentar existencias por la cantidad aceptada. Un reintento identico devuelve el mismo resultado; uno diferente genera conflicto.
4. La consulta CU-03 suma solo cantidades confirmadas, por entrega y articulo. Una recepcion fisica sin confirmar no aumenta ese total. El saldo pendiente debe mostrar las diferencias sin ocultar sobreentregas; su tratamiento requiere acuerdo de la unidad.

## Cambio minimo propuesto para v2

- Conservar `recepcion.estado` para el resultado de la inspeccion y agregar datos separados de confirmacion (fecha y responsable, ambos nulos hasta confirmar). Los estados existentes no deben interpretarse automaticamente como confirmados.
- Incorporar por partida cantidades retenidas y rechazadas y sus motivos/disposiciones. La validacion debe impedir valores negativos y exigir que aceptadas, retenidas y rechazadas sumen lo recibido antes de confirmar. Los datos anteriores deben revisarse antes de exigir esa igualdad: no se deben inventar clasificaciones historicas.
- Registrar si una partida requiere aceptacion tecnica y el estado/evidencia de ese dictamen, para que CU-05 pueda impedir su confirmacion mientras este pendiente.
- Asociar cada detalle confirmado con su movimiento de entrada y una identidad de operacion; debe existir una restriccion que impida duplicar una confirmacion y un mecanismo para comparar el contenido de los reintentos. La columna `movimiento.id_operacion` es unica por movimiento: no basta por si sola como identificador de una confirmacion con varias partidas.
- Garantizar que el articulo de una partida vinculada a una entrega exista en `entrega_prevista_detalle`. Debe acordarse como tratar entregas sin referencia y articulos no previstos.
- La aplicacion de permisos de las tablas nuevas o ampliadas debe contemplar al escritor en la principal y al lector en la replica.

## Compatibilidad y decisiones

- La tabla `almacen.existencia` de v2 usa articulo, lote y ubicacion; CU-35 consulta otro formato. No actualizar la tabla antigua en paralelo sin acordar como reconciliar ambos modelos.
- `recepcion.estado` solo admite EN_VERIFICACION, ACEPTADA, ACEPTADA_PARCIAL y RECHAZADA. ACEPTADA no demuestra que exista un movimiento de inventario.
- Acordar si el alcance permite confirmar una parte de una recepcion mientras otra sigue retenida; esta decision determina si la confirmacion se representa por recepcion o por partida. La ficha exige impedir confirmar lo no aceptado, pero no define esa granularidad.
- Acordar como resolver articulos repetidos, distintas ubicaciones/lotes y sobreentregas en CU-03, asi como identidad y autorizacion de quien confirma.
- No ejecutar la migracion aditiva local `002_entregas_previstas.sql` sobre v2: esas tablas ya existen.

## Criterios de verificacion

- Entrega prevista de 100 unidades: se registran 100, se aceptan 95 y rechazan 5; antes de confirmar, CU-03 muestra cero confirmadas. Despues, inventario aumenta 95 una sola vez y el pendiente es 5.
- Una partida pendiente de dictamen tecnico no se confirma. Ante un fallo de transaccion no cambian ni movimiento ni saldo.
- Dos confirmaciones simultaneas o un reintento no duplican saldos ni movimientos; reutilizar el identificador con contenido distinto produce conflicto.
- La consulta usa la replica y tolera el retraso de replicacion. Probar permisos con los roles reales y conservar datos existentes durante pruebas.
