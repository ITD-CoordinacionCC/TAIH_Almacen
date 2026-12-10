using System.Text.Json;
using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record CapturarRecepcionOrigen(Guid Id,JsonElement Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record RevisarRecepcionOrigen(Guid RecepcionId,JsonElement Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarRecepcionOrigen(Guid RecepcionId) : IRequest<JsonElement?>;
public interface IOrigenesRecepcion
{
    Task<Guid> Registrar(CapturarRecepcionOrigen solicitud,CancellationToken ct);
    Task<Guid> Revisar(RevisarRecepcionOrigen solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(Guid id,CancellationToken ct);
}
public sealed class CapturarRecepcionOrigenHandler(IOrigenesRecepcion origenes) : IRequestHandler<CapturarRecepcionOrigen,Guid>
{
    public Task<Guid> Handle(CapturarRecepcionOrigen solicitud,CancellationToken ct) => origenes.Registrar(solicitud,ct);
}
public sealed class RevisarRecepcionOrigenHandler(IOrigenesRecepcion origenes) : IRequestHandler<RevisarRecepcionOrigen,Guid>
{
    public Task<Guid> Handle(RevisarRecepcionOrigen solicitud,CancellationToken ct) => origenes.Revisar(solicitud,ct);
}
public sealed class ConsultarRecepcionOrigenHandler(IOrigenesRecepcion origenes) : IRequestHandler<ConsultarRecepcionOrigen,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarRecepcionOrigen solicitud,CancellationToken ct) => origenes.Consultar(solicitud.RecepcionId,ct);
}
