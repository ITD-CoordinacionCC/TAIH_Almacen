using MediatR;
using System.Text.Json.Serialization;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record PartidaApertura(string Articulo, string Ubicacion, string? Lote,
    [property: JsonRequired] decimal Cantidad, [property: JsonRequired] decimal Conteo);
public sealed record ImportarApertura(Guid Id, string Folio, DateTimeOffset Corte, decimal TotalActa,
    IReadOnlyList<PartidaApertura> Partidas, Guid Usuario) : IRequest<RevisionApertura>;
public sealed record ConfirmarApertura(Guid Id, Guid Usuario) : IRequest<RevisionApertura>;
public sealed record RevisionApertura(Guid Id, string Folio, decimal TotalActa, string[] Errores, DateTimeOffset? ConfirmadoEn);

public interface IEscrituraApertura
{
    Task<RevisionApertura> Importar(ImportarApertura solicitud, CancellationToken cancellationToken);
    Task<RevisionApertura> Confirmar(ConfirmarApertura solicitud, CancellationToken cancellationToken);
}

public sealed class AperturaHandler(IEscrituraApertura escritura) :
    IRequestHandler<ImportarApertura, RevisionApertura>, IRequestHandler<ConfirmarApertura, RevisionApertura>
{
    public Task<RevisionApertura> Handle(ImportarApertura request, CancellationToken cancellationToken)
        => escritura.Importar(request, cancellationToken);
    public Task<RevisionApertura> Handle(ConfirmarApertura request, CancellationToken cancellationToken)
        => escritura.Confirmar(request, cancellationToken);
}
