using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Integraciones;

public sealed record ConsultarIntegraciones(Guid? Id, string? Folio, string? Estado, int Desplazamiento)
    : IRequest<IReadOnlyList<JsonElement>>;
public sealed record ReprocesarEvento(Guid Id, Guid Actor) : IRequest<ResultadoEntrega?>;
public sealed record ResultadoEntrega(string Estado, string? Diagnostico, string? Acuse);
public interface ILecturaIntegraciones
{
    Task<IReadOnlyList<JsonElement>> Consultar(ConsultarIntegraciones consulta,CancellationToken cancellationToken);
}
public interface IReprocesoIntegraciones
{
    Task<ResultadoEntrega?> Reprocesar(ReprocesarEvento comando,CancellationToken cancellationToken);
}
public sealed class ConsultarIntegracionesHandler(ILecturaIntegraciones lectura)
    : IRequestHandler<ConsultarIntegraciones,IReadOnlyList<JsonElement>>
{
    public Task<IReadOnlyList<JsonElement>> Handle(ConsultarIntegraciones request,CancellationToken cancellationToken)
        => lectura.Consultar(request,cancellationToken);
}
public sealed class ReprocesarEventoHandler(IReprocesoIntegraciones despacho) : IRequestHandler<ReprocesarEvento,ResultadoEntrega?>
{
    public Task<ResultadoEntrega?> Handle(ReprocesarEvento request,CancellationToken cancellationToken)
        => despacho.Reprocesar(request,cancellationToken);
}
