using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Contingencia;

public sealed record PartidaFisica(string Articulo, string Ubicacion, string? Lote, decimal Cantidad, decimal SaldoFinal);
public sealed record DatosFisicos(Guid ResponsableFisico, string Contraparte, IReadOnlyList<PartidaFisica> Partidas);
public sealed record CapturarContingencia(string Folio, string Tipo, DateTimeOffset FechaFisica, DatosFisicos Datos,
    Guid Actor) : IRequest<string>;
public sealed record ConciliarContingencia(string Folio, string FolioDigital, Guid Actor) : IRequest<string>;
public sealed record ConsultarContingencias(string? Folio, bool ConIncidencias, int Desplazamiento) : IRequest<IReadOnlyList<JsonElement>>;

public interface IEscrituraContingencia
{
    Task<string> Capturar(CapturarContingencia captura, CancellationToken cancellationToken);
    Task<string> Conciliar(ConciliarContingencia conciliacion, CancellationToken cancellationToken);
}
public interface ILecturaContingencia
{
    Task<IReadOnlyList<JsonElement>> Consultar(ConsultarContingencias consulta, CancellationToken cancellationToken);
}

public sealed class CapturarContingenciaHandler(IEscrituraContingencia escritura) : IRequestHandler<CapturarContingencia,string>
{
    public Task<string> Handle(CapturarContingencia request, CancellationToken cancellationToken)
        => escritura.Capturar(request,cancellationToken);
}
public sealed class ConciliarContingenciaHandler(IEscrituraContingencia escritura) : IRequestHandler<ConciliarContingencia,string>
{
    public Task<string> Handle(ConciliarContingencia request, CancellationToken cancellationToken)
        => escritura.Conciliar(request,cancellationToken);
}
public sealed class ConsultarContingenciasHandler(ILecturaContingencia lectura) : IRequestHandler<ConsultarContingencias,IReadOnlyList<JsonElement>>
{
    public Task<IReadOnlyList<JsonElement>> Handle(ConsultarContingencias request, CancellationToken cancellationToken)
        => lectura.Consultar(request,cancellationToken);
}
