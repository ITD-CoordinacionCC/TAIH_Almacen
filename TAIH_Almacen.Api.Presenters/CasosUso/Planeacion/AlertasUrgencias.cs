using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record LeerAlertasUrgencias : IRequest<IReadOnlyList<JsonElement>>;
public sealed record AcusarAlertaUrgencias(Guid Id, Guid Personal) : IRequest;
public interface IAlertasUrgencias
{
    Task<IReadOnlyList<JsonElement>> Leer(CancellationToken cancellationToken);
    Task Acusar(Guid id, Guid personal, CancellationToken cancellationToken);
    Task Evaluar(CancellationToken cancellationToken);
}
public sealed class LeerAlertasUrgenciasHandler(IAlertasUrgencias datos)
    : IRequestHandler<LeerAlertasUrgencias,IReadOnlyList<JsonElement>>
{
    public Task<IReadOnlyList<JsonElement>> Handle(LeerAlertasUrgencias request, CancellationToken cancellationToken)
        => datos.Leer(cancellationToken);
}
public sealed class AcusarAlertaUrgenciasHandler(IAlertasUrgencias datos) : IRequestHandler<AcusarAlertaUrgencias>
{
    public Task Handle(AcusarAlertaUrgencias request, CancellationToken cancellationToken)
        => datos.Acusar(request.Id,request.Personal,cancellationToken);
}
