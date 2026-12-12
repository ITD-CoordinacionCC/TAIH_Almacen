using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;

public sealed record SolicitarReabasto(Guid PropuestaId, string Canal, DateTimeOffset LimiteRespuesta, Guid Usuario) : IRequest<string>;
public sealed record RegistrarRespuestaReabasto(string Folio, Guid Operacion, string Tipo, string? Referencia,
    decimal? CantidadConfirmada, string? Motivo, Guid Usuario) : IRequest<string>;

public sealed record PartidaReabasto(string Clave, decimal Cantidad);
public sealed record EnviarMateriales(Guid Operacion, Guid Usuario, string Escenario, PartidaReabasto[] Partidas) : IRequest<string>;
public sealed class EnviarMaterialesHandler(IEscrituraReabasto escritura) : IRequestHandler<EnviarMateriales,string>
{
    public Task<string> Handle(EnviarMateriales request, CancellationToken cancellationToken)
        => escritura.Enviar(request, cancellationToken);
}

public interface IEscrituraReabasto
{
    Task<string> Enviar(EnviarMateriales solicitud, CancellationToken cancellationToken);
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
