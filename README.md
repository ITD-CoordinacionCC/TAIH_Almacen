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

La estructura reserva `PostgreSql/Lectura` para las consultas que admiten desfase y `PostgreSql/Escritura` para comandos y validaciones que requieren el saldo vigente. Las claves previstas en la API son `ConnectionStrings__AlmacenLectura` y `ConnectionStrings__AlmacenEscritura` como variables de entorno. El aprovisionamiento de PostgreSQL y su réplica corresponde a la etapa de persistencia.

Al confirmar un despacho, Surtimiento e Inventario comparten una transacción en la principal para registrar salida, saldo, reserva y evento pendiente. El acuse del área pertenece a un paso posterior. MediatR distribuye solicitudes dentro de Almacén. `Infraestructura/Integraciones` alojará el intercambio con otros módulos.

### Verificación local

Desde la raíz, con el SDK .NET 10 instalado:

```shell
dotnet build TAIH_Almacen.sln --configuration Release
dotnet test TAIH_Almacen.sln --configuration Release
```
