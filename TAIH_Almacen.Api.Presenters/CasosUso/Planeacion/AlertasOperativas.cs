using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record PublicarAlerta(string Tipo, string ClaveEvento, string Ambito, Guid Responsable,
    Guid Actor, DateTimeOffset? EscalarEn) : IRequest<Guid>;
public sealed record AtenderAlerta(Guid Id, Guid Actor, string? Resolucion) : IRequest;
public sealed record ConsultarAlertas(Guid? Id, bool IncluirResueltas) : IRequest<IReadOnlyList<JsonElement>>;

public interface IEscrituraAlertas
{
    Task<Guid> Publicar(PublicarAlerta alerta, CancellationToken cancellationToken);
    Task Atender(AtenderAlerta alerta, CancellationToken cancellationToken);
}

public interface ILecturaAlertas
{
    Task<IReadOnlyList<JsonElement>> Consultar(ConsultarAlertas consulta, CancellationToken cancellationToken);
}

public sealed class PublicarAlertaHandler(IEscrituraAlertas escritura) : IRequestHandler<PublicarAlerta, Guid>
{
    public Task<Guid> Handle(PublicarAlerta request, CancellationToken cancellationToken) =>
        escritura.Publicar(request, cancellationToken);
}
public sealed class AtenderAlertaHandler(IEscrituraAlertas escritura) : IRequestHandler<AtenderAlerta>
{
    public Task Handle(AtenderAlerta request, CancellationToken cancellationToken) =>
        escritura.Atender(request, cancellationToken);
}
public sealed class ConsultarAlertasHandler(ILecturaAlertas lectura) : IRequestHandler<ConsultarAlertas, IReadOnlyList<JsonElement>>
{
    public Task<IReadOnlyList<JsonElement>> Handle(ConsultarAlertas request, CancellationToken cancellationToken) =>
        lectura.Consultar(request, cancellationToken);
}
