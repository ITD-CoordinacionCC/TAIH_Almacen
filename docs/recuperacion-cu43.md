# CU-43 · Restauración y autorización de reapertura

TI ejecuta el procedimiento en una instancia de recuperación de PostgreSQL 15 en localhost, separada de la principal y su réplica. Utilizar los clientes de PostgreSQL 15 en el PATH y una cuenta administrativa de esa instancia. Preparar los roles de la aplicación antes de restaurar para poder recuperar sus permisos. El script siempre crea una base nueva con nombre aleatorio. El expediente de revisión queda dentro de esa base.

## Preparación

1. Registrar el incidente, la hora de inicio y los objetivos aprobados en segundos. RTO es el plazo desde el inicio del incidente hasta la reapertura. RPO es la ventana de pérdida tolerada.
2. Usar una copia confiable de `pg_dump -Fc`, su SHA-256 registrado al generar el respaldo y la fecha del corte consistente con zona horaria. Comparar el archivo con el hash del registro de respaldos. Conservar ambos por separado.
3. Operación entrega un control independiente de folios posteriores al corte que deben estar presentes o reconstruirse, incluidos los soportes de CU-41. Guardarlo como arreglo JSON UTF-8. Ejemplo: `[{"tipo":"RECEPCION","folio":"REC-184"},{"tipo":"CONTINGENCIA","folio":"CONT-08"}]`. Se admiten también `SALIDA`, `REABASTO`, `APERTURA`, `MANTENIMIENTO`, `PRESTAMO_EQUIPO` y `REVISION_EQUIPO`. Para una revisión usar su `operacionId` como folio. Usar `[]` si Operación comprobó que no hay folios posteriores.

## Ejecución

Completar las variables del ejemplo con los valores del incidente. Configurar la autenticación local mediante el mecanismo habitual de PostgreSQL.

```powershell
$restaurar = '.\infra\postgres\recuperacion\Restaurar-Almacen.ps1'
& $restaurar -Puerto $puertoDeRecuperacion -Respaldo $archivoDump -Sha256 $hashRegistrado `
    -Corte $fechaDelCorte -InicioIncidente $horaDeclarada -RpoSegundos $objetivoRpo `
    -RtoSegundos $objetivoRto -ControlFolios $archivoJson -Incidente $folioIncidente
```

El informe compara existencias con el último saldo del kárdex por artículo, ubicación y lote. También revisa los bloqueos por reserva o cuarentena, las referencias de movimientos, los vínculos de contingencia y los folios del control. Para entradas y salidas exige el movimiento asociado. La duración de la restauración, el tiempo desde el incidente y la distancia entre el incidente y el corte se expresan en segundos. Esta última medida es una **ventana potencial de pérdida**. La lista de folios permite comprobar las operaciones concretas que aún faltan.

## Revisión y reapertura

El verificador actual requiere las estructuras hasta la migración 026. Además
del inventario de consumibles, informa `equipos_inconsistentes`: custodia que
no coincide con asignaciones o reservas, reservas sin autorización, piezas que
exceden lo autorizado, retornos domiciliarios liberados sin dictamen APTO y
dictámenes inconsistentes con su asignación, resultado o bitácora. Esas
inconsistencias bloquean la reapertura. Una copia anterior al esquema actual
requiere revisar su compatibilidad y migración en recuperación antes de operar;
no se autoriza automáticamente omitiendo los controles nuevos.

- **ESCALADA**. Conservar la copia, el diagnóstico y el nombre de la base de ensayo. Si el archivo está dañado o el corte supera el RPO, TI selecciona otra copia verificada o reconstruye una instancia con la cadena de respaldo y WAL aprobada. Si hay folios pendientes, Inventario valida sus documentos y autoriza su reconstrucción mediante los flujos ordinarios. Registrar cualquier incumplimiento de RTO en el incidente y someter la excepción al procedimiento de TI. Repetir la revisión después de conciliar.
- **PENDIENTE_AUTORIZACION**. Los controles pasaron. El responsable de inventario coteja las evidencias y el acta con TI.
- **REAPERTURA_AUTORIZADA**. El operador administrativo registra al responsable y el acta. El cambio de conexiones y la reapertura efectiva quedan a cargo de TI según el procedimiento aprobado.

```powershell
& $restaurar -Puerto $puertoDeRecuperacion -BaseRecuperada $baseDelEnsayo
& $restaurar -Puerto $puertoDeRecuperacion -BaseRecuperada $baseDelEnsayo `
    -Autoriza $responsableInventario -Acta $referenciaDelActa
```

Cada revisión se añade a `recuperacion.revision` con hora y usuario de PostgreSQL. La autorización vuelve a comprobar todos los controles. Exportar el informe y el acta al expediente del incidente antes de retirar la copia de ensayo. Un fallo de hash ocurre antes de crear la base y queda en la salida de error del procedimiento.

## Ensayo reproducible hasta la migración 026

Desde la raíz del repositorio, ejecutar `python scripts/probar_recuperacion_aislada.py`.
Requiere Docker, PostgreSQL 15 y PowerShell. Crea una base temporal de origen y
un contenedor de recuperación sin puerto publicado ni volumen persistente.
No modifica `hsp_almacen` ni las claves de los roles existentes.

La preparación contiene cinco equipos: reservado, asignado, retorno pendiente,
en mantenimiento y apto; cuatro asignaciones, una reserva, dos dictámenes,
un préstamo con operación idempotente y dos reportes de Piso (abierto/cerrado).
El dictamen se registra mediante la función real de 026; el resto de los estados
se prepara con datos sintéticos. No sustituye las pruebas HTTP de creación,
autorización, entrega y devolución de préstamos.

Se compara una huella SHA-256 de tablas de equipos, solicitudes, asignaciones,
reservas, operaciones, reportes, dictámenes, historial, bitácora y eventos, junto
con permisos críticos. Después de restaurar se comprueban el reintento sin
duplicados, la prohibición de editar directamente dictámenes/bitácora y una
nueva revisión con el escritor dentro de ROLLBACK. La huella debe conservarse.

Se inyectan inconsistencias sintéticas para comprobar que ninguna autoriza
reapertura: reserva/custodia contradictorias, retorno sin dictamen, resultado
de dictamen alterado y folios faltantes de préstamo, reporte o revisión. Después
de cada corrección se vuelve a exigir consistencia. También se conservan los
rechazos de hash incorrecto, saldos/folios inválidos e incumplimiento RPO/RTO.

La ejecución del 11 de diciembre de 2026 aprobó todos los controles. Restauración:
0.913 segundos; autorización inicial: 2.631 segundos desde el incidente simulado;
ventana simulada de pérdida: 10.007 segundos (objetivos de ensayo 300 y 120
segundos). Estas cifras corresponden a una base sintética pequeña y no validan
los objetivos ni la infraestructura de producción. La evidencia local está en
`TestResults/recuperacion-aislada/resultado.json`, `ensayo.log` y `ensayo.dump`.
