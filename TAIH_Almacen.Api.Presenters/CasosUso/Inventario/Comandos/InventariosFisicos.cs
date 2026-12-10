using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record PlanInventarioFisico(Guid Id,string Folio,string Tipo,DateOnly ProgramadoPara,
    Guid ResponsableId,IReadOnlyList<Guid> Ubicaciones,IReadOnlyList<Guid> Articulos,IReadOnlyList<Guid> Contadores);
public sealed record PlanificarInventarioFisico(PlanInventarioFisico Plan,Guid UsuarioId) : IRequest<Guid>;
public sealed record AbrirInventarioFisico(Guid Id,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarInventarioFisico(Guid Id) : IRequest<JsonElement?>;
public interface IInventariosFisicos
{
    Task<Guid> Planificar(PlanificarInventarioFisico solicitud,CancellationToken ct);
    Task<Guid> Abrir(AbrirInventarioFisico solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(Guid id,CancellationToken ct);
}
public sealed class PlanificarInventarioFisicoHandler(IInventariosFisicos inventarios) : IRequestHandler<PlanificarInventarioFisico,Guid>
{
    public Task<Guid> Handle(PlanificarInventarioFisico solicitud,CancellationToken ct) => inventarios.Planificar(solicitud,ct);
}
public sealed class AbrirInventarioFisicoHandler(IInventariosFisicos inventarios) : IRequestHandler<AbrirInventarioFisico,Guid>
{
    public Task<Guid> Handle(AbrirInventarioFisico solicitud,CancellationToken ct) => inventarios.Abrir(solicitud,ct);
}
public sealed class ConsultarInventarioFisicoHandler(IInventariosFisicos inventarios) : IRequestHandler<ConsultarInventarioFisico,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarInventarioFisico solicitud,CancellationToken ct) => inventarios.Consultar(solicitud.Id,ct);
}
