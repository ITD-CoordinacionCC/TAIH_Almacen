using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarUbicaciones(string? Almacen) : IRequest<IReadOnlyList<Ubicacion>>;
public sealed record Ubicacion(Guid Id, string Almacen, Guid? AreaId, string Clave, string? Descripcion, string Condicion, bool Activo);
public interface ILecturaUbicaciones
{
    Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarUbicaciones consulta, CancellationToken cancelacion);
}
public sealed class ConsultarUbicacionesHandler(ILecturaUbicaciones ubicaciones) : IRequestHandler<ConsultarUbicaciones, IReadOnlyList<Ubicacion>>
{
    public Task<IReadOnlyList<Ubicacion>> Handle(ConsultarUbicaciones request, CancellationToken cancellationToken)
        => ubicaciones.Consultar(request, cancellationToken);
}
