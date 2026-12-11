using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarUbicaciones(string? Almacen) : IRequest<IReadOnlyList<Ubicacion>>;
public sealed record Ubicacion(Guid Id, string Almacen, Guid? AreaId, string Clave, string? Descripcion, string Condicion, bool Activo,
    string Zona = "SIN-ASIGNAR", decimal? CapacidadMaxima = null, string? UnidadCapacidad = null, decimal? Ocupacion = null, decimal? CapacidadDisponible = null);
public sealed record ConsultarAlternativasUbicacion(Guid ArticuloId, decimal Cantidad, string Almacen, Guid? ExcluirId) : IRequest<IReadOnlyList<Ubicacion>>;
public interface IAlternativasUbicacion
{
    Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarAlternativasUbicacion consulta, CancellationToken ct);
}
public sealed class ConsultarAlternativasUbicacionHandler(IAlternativasUbicacion ubicaciones) : IRequestHandler<ConsultarAlternativasUbicacion,IReadOnlyList<Ubicacion>>
{
    public Task<IReadOnlyList<Ubicacion>> Handle(ConsultarAlternativasUbicacion request,CancellationToken ct) => ubicaciones.Consultar(request,ct);
}
public interface ILecturaUbicaciones
{
    Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarUbicaciones consulta, CancellationToken cancelacion);
}
public sealed class ConsultarUbicacionesHandler(ILecturaUbicaciones ubicaciones) : IRequestHandler<ConsultarUbicaciones, IReadOnlyList<Ubicacion>>
{
    public Task<IReadOnlyList<Ubicacion>> Handle(ConsultarUbicaciones request, CancellationToken cancellationToken)
        => ubicaciones.Consultar(request, cancellationToken);
}
