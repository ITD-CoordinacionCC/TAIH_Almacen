using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record AprobarExcepcionRotacion(Guid OperacionId, Guid DetalleId, Guid ExistenciaId,
    int DiasMinimosDestino, decimal Cantidad, string Motivo, Guid Responsable) : IRequest<Guid>;
public interface IExcepcionesRotacion
{
    Task<Guid> Registrar(AprobarExcepcionRotacion datos, CancellationToken ct);
}
public sealed class AprobarExcepcionRotacionHandler(IExcepcionesRotacion escritura) : IRequestHandler<AprobarExcepcionRotacion,Guid>
{
    public Task<Guid> Handle(AprobarExcepcionRotacion datos,CancellationToken ct) => escritura.Registrar(datos,ct);
}
