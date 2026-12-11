using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record CambiarEstadoUbicacion(Guid Id, bool Activo, string Motivo, Guid Usuario)
    : IRequest<EstadoUbicacion?>;
public sealed record EstadoUbicacion(Guid Id, bool Activo, bool Modificado);

public interface IEstadoUbicacion
{
    Task<EstadoUbicacion?> Cambiar(CambiarEstadoUbicacion comando, CancellationToken ct);
}

public sealed class CambiarEstadoUbicacionHandler(IEstadoUbicacion ubicaciones)
    : IRequestHandler<CambiarEstadoUbicacion, EstadoUbicacion?>
{
    public Task<EstadoUbicacion?> Handle(CambiarEstadoUbicacion request, CancellationToken cancellationToken)
        => ubicaciones.Cambiar(request, cancellationToken);
}
