using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record DatosTurno(int? DemandaPrevista,string? FuentePronostico,Guid Almacen,Guid Abasto,Guid Jefatura,
    Guid EscalarA,int MinutosAcuse,string ClaveTurno);
public sealed record EvaluarDeficit(Guid Operacion,Guid Tipo,DateOnly Desde,DateOnly Hasta,DatosTurno Turno,Guid Actor) : IRequest<Guid>;
public sealed record ConsultarDeficit(Guid Evaluacion) : IRequest<JsonElement?>;

public interface IEscrituraDeficit
{
    Task<Guid> Evaluar(EvaluarDeficit comando,CancellationToken cancellationToken);
}
public interface ILecturaDeficit
{
    Task<JsonElement?> Consultar(Guid id,CancellationToken cancellationToken);
}
public sealed class EvaluarDeficitHandler(IEscrituraDeficit escritura) : IRequestHandler<EvaluarDeficit,Guid>
{
    public Task<Guid> Handle(EvaluarDeficit request,CancellationToken cancellationToken) => escritura.Evaluar(request,cancellationToken);
}
public sealed class ConsultarDeficitHandler(ILecturaDeficit lectura) : IRequestHandler<ConsultarDeficit,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarDeficit request,CancellationToken cancellationToken) => lectura.Consultar(request.Evaluacion,cancellationToken);
}
