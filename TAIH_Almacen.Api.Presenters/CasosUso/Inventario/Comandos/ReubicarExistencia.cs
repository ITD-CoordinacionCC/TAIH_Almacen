using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record ReubicarExistencia(Guid OperacionId, Guid ExistenciaOrigenId, Guid UbicacionDestinoId,
    decimal Cantidad, Guid UsuarioId) : IRequest<Guid>;

public interface IReubicaciones
{
    Task<Guid> Registrar(ReubicarExistencia solicitud, CancellationToken cancelacion);
}

public sealed class ReubicarExistenciaHandler(IReubicaciones escritura) : IRequestHandler<ReubicarExistencia, Guid>
{
    public Task<Guid> Handle(ReubicarExistencia solicitud, CancellationToken cancelacion)
        => escritura.Registrar(solicitud, cancelacion);
}
