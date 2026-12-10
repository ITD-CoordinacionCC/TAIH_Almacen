using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record SeleccionarRotacion(Guid DetalleSolicitudId, int DiasMinimosDestino) : IRequest<IReadOnlyList<CandidatoRotacion>>;
public sealed record CandidatoRotacion(Guid ExistenciaId, Guid? LoteId, Guid UbicacionId, DateOnly? Caducidad, decimal Disponible, decimal Sugerida);
public interface ISeleccionRotacion
{
    Task<IReadOnlyList<CandidatoRotacion>> Consultar(SeleccionarRotacion solicitud, CancellationToken ct);
}
public sealed class SeleccionarRotacionHandler(ISeleccionRotacion lectura) : IRequestHandler<SeleccionarRotacion,IReadOnlyList<CandidatoRotacion>>
{
    public Task<IReadOnlyList<CandidatoRotacion>> Handle(SeleccionarRotacion solicitud,CancellationToken ct) => lectura.Consultar(solicitud,ct);
}
