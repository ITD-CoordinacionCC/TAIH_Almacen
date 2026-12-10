using System.Text.Json;
using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record RegistrarExcepcionEntrega(Guid Id,string Referencia,string Tipo,string Motivo,JsonElement Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record AclararExcepcionEntrega(Guid Id,JsonElement Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarSeguimientoEntrega(string Referencia) : IRequest<JsonElement?>;
public interface IExcepcionesEntrega
{
    Task<Guid> Registrar(RegistrarExcepcionEntrega solicitud,CancellationToken ct);
    Task<Guid> Aclarar(AclararExcepcionEntrega solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(string referencia,CancellationToken ct);
}
public sealed class RegistrarExcepcionEntregaHandler(IExcepcionesEntrega servicio) : IRequestHandler<RegistrarExcepcionEntrega,Guid>
{
    public Task<Guid> Handle(RegistrarExcepcionEntrega solicitud,CancellationToken ct) => servicio.Registrar(solicitud,ct);
}
public sealed class AclararExcepcionEntregaHandler(IExcepcionesEntrega servicio) : IRequestHandler<AclararExcepcionEntrega,Guid>
{
    public Task<Guid> Handle(AclararExcepcionEntrega solicitud,CancellationToken ct) => servicio.Aclarar(solicitud,ct);
}
public sealed class ConsultarSeguimientoEntregaHandler(IExcepcionesEntrega servicio) : IRequestHandler<ConsultarSeguimientoEntrega,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarSeguimientoEntrega solicitud,CancellationToken ct) => servicio.Consultar(solicitud.Referencia,ct);
}
