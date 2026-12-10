using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record ResolverMerma(Guid Id, Guid Operador, string Evidencia, string? Disposicion)
    : IRequest<EstadoMerma?>;
public sealed record EstadoMerma(Guid Id, string Folio, decimal Cantidad, string Causa,
    string Estado, Guid? AutorizadoPor, string? Disposicion);

public interface IResolucionMerma
{
    Task<EstadoMerma?> Resolver(ResolverMerma resolucion, CancellationToken ct);
}

public sealed class ResolverMermaHandler(IResolucionMerma resolucion)
    : IRequestHandler<ResolverMerma, EstadoMerma?>
{
    public Task<EstadoMerma?> Handle(ResolverMerma solicitud, CancellationToken ct)
        => resolucion.Resolver(solicitud, ct);
}