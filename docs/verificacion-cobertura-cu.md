# Verificación adicional de casos de uso

La suite `CoberturaFlujosPendientesTests` prueba criterios del catálogo
`Casos_de_uso_Almacen.docx` que no recorría la regresión anterior. Usa la API
de pruebas, el escritor de PostgreSQL y la réplica. Los datos de preparación
tienen UUID propios y se eliminan con la base temporal del preparador.

Desde Windows, con Python, .NET 10 y el Compose v2 saludable:

```powershell
python scripts/probar_recepcion_pendientes.py
```

Se agregaron escenarios de clave inactiva e histórico (CU-01), ubicaciones
(CU-02), cuarentena y caducidad por HTTP y servicio automático (CU-10/11),
autorización y separación de funciones (CU-15), segunda entrega y seguimiento
por área (CU-17/21), cancelación y reprogramación (CU-20), prioridad de reparto
(CU-22), reintegro/cuarentena/merma de devoluciones (CU-23), despacho de
transferencia (CU-24), merma vinculada a conteo (CU-30) y retiro por destino
(CU-32).

Las dependencias de identidad se simulan dentro del servidor HTTP de pruebas.
Las escrituras de negocio usan el rol escritor real. La preparación de datos y
la lectura de aserciones usan administrador. El servicio de caducidades se
registra explícitamente en su host de prueba para ejercitar su ejecución
inmediata; no se espera una hora ni se cambia la configuración del ambiente.

## Correcciones verificadas

La proteccion del criterio de CU-02 se implementa con las migraciones 022 y 023,
la operacion de cambio de estado y la configuracion de capacidad/perfil. Se
conserva la prueba original del escritor y se agregan escenarios HTTP y de
concurrencia; consultar [CU-02](CU02-estado-ubicaciones.md).

La prueba de reintento identico de CU-23 comprueba que no se dupliquen saldo ni
registro y exige devolver el resultado original. La correccion de este contrato
se incorporo desde `develop` (commit `ba4daa8`); la expectativa de la prueba no
se relajo ni se omitio el escenario.

## Ensayo de recuperación

```powershell
python scripts/probar_recuperacion_aislada.py
```

El ensayo crea una base temporal de origen con esquema y migraciones hasta 026,
registra una apertura, obtiene un respaldo PostgreSQL 15 y lo restaura en un
contenedor PostgreSQL 15 separado, sin volumen persistente ni puerto publicado.
Ejecuta el `Restaurar-Almacen.ps1` original con clientes 15 del contenedor;
las funciones auxiliares solo adaptan las rutas y el transporte de los comandos.

Comprueba hash, saldo contra kárdex, folios, autorización de reapertura y bloqueo
ante inconsistencias o incumplimiento de RPO/RTO. Conserva informe JSON, respaldo
y log bajo `TestResults/recuperacion-aislada`; retira la base de origen y la
instancia de recuperación incluso si falla el ensayo. No modifica `hsp_almacen`.

Los tiempos medidos corresponden a una base pequeña sintética; no predicen la
duración de restaurar una base de producción ni validan infraestructura real de
respaldo o disponibilidad.

Incluye reportes abiertos/cerrados de Piso, un préstamo con reserva y asignación
vigentes, retornos bloqueados, dictámenes de mantenimiento y aptitud, operaciones
idempotentes, historial, bitácora y eventos. Compara una huella SHA-256 de los
datos y permisos críticos antes y después de restaurar; comprueba el reintento
de dictamen y la continuación del flujo con el escritor dentro de ROLLBACK.
Las inconsistencias de custodia/reserva, liberación sin dictamen, dictamen
alterado y folios de equipos faltantes impiden autorizar la reapertura.

## Interpretación de cobertura

Las líneas y ramas informadas por Coverlet corresponden a C#. Las funciones
PL/pgSQL se comprueban mediante aserciones SQL y HTTP, pero no entran en ese
porcentaje. Una prueba puede recorrer varios casos de uso. La aprobación de la
suite no sustituye los ensayos entre módulos desplegados con identidades y
canales institucionales.
