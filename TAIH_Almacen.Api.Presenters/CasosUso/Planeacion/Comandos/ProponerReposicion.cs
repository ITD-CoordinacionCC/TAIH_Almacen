using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;

public sealed record ProponerReposicion(string Clave, bool ConsiderarEntradas, Guid Usuario) : IRequest<ResultadoReposicion?>;
public sealed record ResultadoReposicion(bool BajoReorden, Guid? AlertaId, decimal? CantidadSugerida);

public interface IEscrituraReposicion
{
    Task<ResultadoReposicion?> Proponer(ProponerReposicion propuesta, CancellationToken cancellationToken);
}

public sealed class ProponerReposicionHandler(IEscrituraReposicion escritura)
    : IRequestHandler<ProponerReposicion, ResultadoReposicion?>
{
    public Task<ResultadoReposicion?> Handle(ProponerReposicion request, CancellationToken cancellationToken)
        => escritura.Proponer(request, cancellationToken);
}
