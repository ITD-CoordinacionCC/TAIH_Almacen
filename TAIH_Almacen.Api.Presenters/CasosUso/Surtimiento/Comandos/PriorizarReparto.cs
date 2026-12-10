using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record PriorizarReparto(Guid ArticuloId, Guid Operador, string Justificacion)
    : IRequest<IReadOnlyList<AsignacionReparto>>;
public sealed record AsignacionReparto(string Folio, string Prioridad, decimal Demanda,
    decimal Asignada, decimal Remanente);

public interface IRepartoExistencias
{
    Task<IReadOnlyList<AsignacionReparto>> Repartir(PriorizarReparto reparto, CancellationToken ct);
}

public sealed class PriorizarRepartoHandler(IRepartoExistencias existencias)
    : IRequestHandler<PriorizarReparto, IReadOnlyList<AsignacionReparto>>
{
    public Task<IReadOnlyList<AsignacionReparto>> Handle(PriorizarReparto reparto, CancellationToken ct)
        => existencias.Repartir(reparto, ct);
}