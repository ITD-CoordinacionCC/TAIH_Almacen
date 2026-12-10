using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public enum AccionInvestigacion { Ordenar, Recontar, Resolver }
public sealed record GestionarInvestigacion(Guid Id,AccionInvestigacion Accion,JsonElement Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarInvestigacion(Guid Id) : IRequest<JsonElement?>;
public interface IInvestigacionesConteo
{
    Task<Guid> Ejecutar(GestionarInvestigacion solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(Guid id,CancellationToken ct);
}
public sealed class GestionarInvestigacionHandler(IInvestigacionesConteo investigaciones) : IRequestHandler<GestionarInvestigacion,Guid>
{
    public Task<Guid> Handle(GestionarInvestigacion solicitud,CancellationToken ct) => investigaciones.Ejecutar(solicitud,ct);
}
public sealed class ConsultarInvestigacionHandler(IInvestigacionesConteo investigaciones) : IRequestHandler<ConsultarInvestigacion,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarInvestigacion solicitud,CancellationToken ct) => investigaciones.Consultar(solicitud.Id,ct);
}
