using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;

public sealed record SolicitarReabasto(Guid PropuestaId, string Canal, DateTimeOffset LimiteRespuesta, Guid Usuario) : IRequest<string>;
public sealed record RegistrarRespuestaReabasto(string Folio, Guid Operacion, string Tipo, string? Referencia,
    decimal? CantidadConfirmada, string? Motivo, Guid Usuario) : IRequest<string>;

public interface IEscrituraReabasto
{
    Task<string> Solicitar(SolicitarReabasto solicitud, CancellationToken cancellationToken);
    Task<string> Responder(RegistrarRespuestaReabasto respuesta, CancellationToken cancellationToken);
}

public sealed class SolicitarReabastoHandler(IEscrituraReabasto escritura) : IRequestHandler<SolicitarReabasto,string>
{
    public Task<string> Handle(SolicitarReabasto request, CancellationToken cancellationToken)
        => escritura.Solicitar(request, cancellationToken);
}

public sealed class RegistrarRespuestaReabastoHandler(IEscrituraReabasto escritura) : IRequestHandler<RegistrarRespuestaReabasto,string>
{
    public Task<string> Handle(RegistrarRespuestaReabasto request, CancellationToken cancellationToken)
        => escritura.Responder(request, cancellationToken);
}
