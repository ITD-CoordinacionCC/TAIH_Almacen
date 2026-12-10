using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record EvaluarCaducidades : IRequest<int>;
public interface IEvaluacionCaducidad
{
    Task<int> Ejecutar(CancellationToken ct);
}
public sealed class EvaluarCaducidadesHandler(IEvaluacionCaducidad evaluacion) : IRequestHandler<EvaluarCaducidades,int>
{
    public Task<int> Handle(EvaluarCaducidades solicitud, CancellationToken ct) => evaluacion.Ejecutar(ct);
}
