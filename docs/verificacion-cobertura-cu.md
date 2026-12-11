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

## Hallazgo de CU-02

`Cu02NoPermiteInhabilitarUbicacionConSaldo` exige que la persistencia impida al
escritor inhabilitar una ubicación con existencias. La operación se realiza por
SQL porque actualmente no existe un endpoint de inactivación. Esta comprobación
no representa una llamada HTTP que haya fallado: detecta que el criterio no
tiene una operación y una protección completas. La prueba permanece sin omitir
para conservar visible el resultado; no se ha cambiado código de negocio.

## Contrato de reintento en devoluciones

La prueba de reintento idéntico de CU-23 comprueba primero que el saldo y el
registro no se dupliquen, y después exige devolver la respuesta original,
conforme a la regla transversal del catálogo. La implementación actual
responde `409` al repetir la operación: protege el saldo, pero no satisface
esa respuesta de reintento. Esta diferencia se conserva como prueba fallida
independiente de los escenarios de reintegro, cuarentena y merma.

## Ensayo de recuperación

```powershell
python scripts/probar_recuperacion_aislada.py
```

El ensayo crea una base temporal de origen con esquema y migraciones hasta 023,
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

## Interpretación de cobertura

Las líneas y ramas informadas por Coverlet corresponden a C#. Las funciones
PL/pgSQL se comprueban mediante aserciones SQL y HTTP, pero no entran en ese
porcentaje. Una prueba puede recorrer varios casos de uso. La aprobación de la
suite no sustituye los ensayos entre módulos desplegados con identidades y
canales institucionales.
