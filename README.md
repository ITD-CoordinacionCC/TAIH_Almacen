# TAIH_Almacen
Módulo de Almacén del sistema hospitalario. La solución `TAIH_Almacen.sln` utiliza .NET 10 y conserva la división en cinco proyectos de Prestamos.

| Proyecto | Responsabilidad |
| --- | --- |
| `TAIH_Almacen.Api` | Controladores HTTP, configuración e inyección de dependencias. |
| `TAIH_Almacen.Api.Domain` | Entidades y reglas de inventario compartidas por los procesos, como la elegibilidad de un lote. |
| `TAIH_Almacen.Api.Presenters` | Casos de uso CQRS, sus manejadores MediatR y las interfaces de persistencia que necesitan. |
| `TAIH_Almacen.Api.Infraestructura` | Acceso a PostgreSQL, migraciones e intercambio de mensajes con otros módulos. |
| `TAIH_Almacen.Api.Test` | Pruebas unitarias de reglas y casos de uso, y pruebas de integración de API y persistencia. |

### Distribución entre los tres integrantes

En `Presenters/CasosUso`, cada proceso tiene carpetas de comandos y consultas. El mensaje y su manejador se colocan juntos dentro del proceso. Los identificadores corresponden al catálogo de Almacén.

| Proceso | Casos | Primer flujo compartido |
| --- | --- | --- |
| Inventario | CU-01–13, 26–32, 35–36 y 40 | Confirmar la recepción de las partidas aceptadas y explicar su saldo mediante el kárdex. |
| Surtimiento | CU-14–25 y 38 | Autorizar una solicitud de Piso, reservar por lote, despachar y registrar el acuse y el pendiente. |
| Planeación | CU-33–34, 37, 39 y 41–49 | Comunicar la salida confirmada, conciliar reintentos y usar los saldos para calcular cobertura por insumos. |

### Lectura, escritura e integración

CU-35 consulta la réplica mediante `ConnectionStrings__AlmacenLectura`. Los comandos futuros usarán la principal con `ConnectionStrings__AlmacenEscritura`. Un cambio confirmado en la principal puede tardar en aparecer en la consulta.

Al confirmar un despacho, Surtimiento e Inventario comparten una transacción en la principal para registrar salida, saldo, reserva y evento pendiente. El acuse del área pertenece a un paso posterior. MediatR distribuye solicitudes dentro de Almacén. `Infraestructura/Integraciones` alojará el intercambio con otros módulos.

### Verificación local

Desde la raíz, con el SDK .NET 10 instalado:

```shell
dotnet build TAIH_Almacen.sln --configuration Release
dotnet test TAIH_Almacen.sln --configuration Release
```

### CU-35 con el esquema anterior

Para el entorno v2, usa la guía [Almacén v2](README_Almacen_v2.md).
La configuración siguiente usa `compose.yaml` y el modelo anterior.

Desde PowerShell, con Docker Compose disponible, define tres contraseñas locales diferentes (alfanuméricas para los comandos siguientes). Conserva esos valores si reutilizas los volúmenes. La principal inicializa el esquema y los roles la primera vez. La réplica obtiene una copia física y recibe los cambios por streaming.

```powershell
$env:ALMACEN_ADMIN_PASSWORD = Read-Host 'Clave local de postgres'
$env:ALMACEN_LECTOR_PASSWORD = Read-Host 'Clave local de almacen_lector'
$env:ALMACEN_REPLICA_PASSWORD = Read-Host 'Clave local de replicador'
docker compose up -d --wait
$env:ALMACEN_TEST_ESCRITURA = "Host=127.0.0.1;Port=55432;Database=almacen;Username=postgres;Password=$env:ALMACEN_ADMIN_PASSWORD"
$env:ALMACEN_TEST_LECTURA = "Host=127.0.0.1;Port=55433;Database=almacen;Username=almacen_lector;Password=$env:ALMACEN_LECTOR_PASSWORD"
$env:ConnectionStrings__AlmacenLectura = $env:ALMACEN_TEST_LECTURA
$env:Inventario__Modelo = 'Anterior'
dotnet test TAIH_Almacen.sln -c Release
```

La prueba de integración requiere ambas variables `ALMACEN_TEST_*`. Comprueba el modo de recuperación de la réplica, inserta saldos de prueba en dos almacenes de la principal y llama al endpoint HTTP con un JWT de prueba. Verifica la autorización, el aislamiento por almacén y las 70 unidades libres de 95 físicas, 20 reservadas y 5 no surtibles. Al terminar elimina sus filas. Para detener las instancias y conservar los datos, usa `docker compose down`.

`GET /api/inventario?unidad=U1&almacen=A` requiere unidad y almacén. Admite filtros por `clave`, `lote`, `ubicacion` y `estado` (Libre, Reservado o NoSurtible). El estado selecciona saldos con unidades en esa condición. Cada fila devuelve el saldo completo de esa ubicación y lote. Un artículo sin control de lote devuelve `lote: null`. Una búsqueda sin coincidencias devuelve una lista vacía.

La API requiere un JWT Bearer válido con el claim `permiso=almacen.inventario.leer`. Para conectarla a Seguridad, configura `Authentication__Schemes__Bearer__Authority` y `Authentication__Schemes__Bearer__ValidAudiences__0` con el emisor y la audiencia acordados con ese equipo. La llave efímera del proyecto de pruebas solo existe dentro del proceso de pruebas.

### Revisión de los cambios

Para cada PR a `develop`, identifica el CU, su criterio de aceptación y la prueba que lo cubre. El workflow compila en Release y el trabajo de pruebas levanta la principal y la réplica. Un compañero puede revisar el recorrido desde el controlador, pasando por MediatR, hasta la consulta parametrizada. La rúbrica docente determina los criterios adicionales de auditoría.

### Tablas y permisos de CU-03

En un volumen nuevo, Compose ejecuta `002_entregas_previstas.sql` despues de crear
el rol lector y aplica `infra/postgres/permisos_entregas_previstas.sql`. La
migracion incorpora los catalogos necesarios y las tablas de entregas previstas;
no modifica la tabla de existencias de CU-35. Los cambios llegan a la replica.

Los scripts de inicializacion no se ejecutan de nuevo sobre volumenes existentes.
En una base existente, primero debe comprobarse que no existan las tablas de la
migracion ni datos que deban conciliarse. Despues un administrador puede aplicar,
en orden, la migracion y el script de permisos en la principal. No elimines los
volumenes para actualizar una base con datos. Este esquema todavia no integra las
existencias de CU-35 con el modelo de inventario del SQL v2.
