using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record ConsumoPorEvento(Guid ArticuloId, decimal Cantidad);
public sealed record GuardarFicha(Guid Id, Guid Tipo, string Unidad, DateOnly Desde, Guid[] Criticos,
    ConsumoPorEvento[] Consumos, Guid Actor) : IRequest<Guid>;
public sealed record AprobarFicha(Guid Id, string Evidencia, Guid Actor) : IRequest<Guid>;
public sealed record ConsultarFicha(Guid? Id, Guid? Tipo, DateOnly? Fecha) : IRequest<JsonElement?>;

public interface IEscrituraFichas
{
    Task<Guid> Guardar(GuardarFicha ficha, CancellationToken cancellationToken);
    Task<Guid> Aprobar(AprobarFicha ficha, CancellationToken cancellationToken);
}
public interface ILecturaFichas
{
    Task<JsonElement?> Consultar(ConsultarFicha consulta, CancellationToken cancellationToken);
}
public sealed class GuardarFichaHandler(IEscrituraFichas escritura) : IRequestHandler<GuardarFicha,Guid>
{
    public Task<Guid> Handle(GuardarFicha request, CancellationToken cancellationToken) => escritura.Guardar(request,cancellationToken);
}
public sealed class AprobarFichaHandler(IEscrituraFichas escritura) : IRequestHandler<AprobarFicha,Guid>
{
    public Task<Guid> Handle(AprobarFicha request, CancellationToken cancellationToken) => escritura.Aprobar(request,cancellationToken);
}
public sealed class ConsultarFichaHandler(ILecturaFichas lectura) : IRequestHandler<ConsultarFicha,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarFicha request, CancellationToken cancellationToken) => lectura.Consultar(request,cancellationToken);
}
