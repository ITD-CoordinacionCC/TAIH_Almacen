using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public enum AccionTramite { Crear, Resolver, Despachar, Reponer, Acusar }
public sealed record GestionarTramiteCaducidad(Guid Id, AccionTramite Accion, Guid Responsable, JsonElement Datos) : IRequest<Guid>;
public sealed record ConsultarTramiteCaducidad(Guid Id) : IRequest<JsonElement?>;
public sealed record ConsultarCandidatosCaducidad : IRequest<JsonElement>;

public interface ITramitesCaducidad
{
    Task<JsonElement> ConsultarCandidatos(CancellationToken ct);
    Task<Guid> Ejecutar(GestionarTramiteCaducidad solicitud, CancellationToken ct);
    Task<JsonElement?> Consultar(Guid id, CancellationToken ct);
}
public sealed class ConsultarCandidatosCaducidadHandler(ITramitesCaducidad tramites) : IRequestHandler<ConsultarCandidatosCaducidad,JsonElement>
{
    public Task<JsonElement> Handle(ConsultarCandidatosCaducidad solicitud,CancellationToken ct) => tramites.ConsultarCandidatos(ct);
}
public sealed class GestionarTramiteCaducidadHandler(ITramitesCaducidad tramites) : IRequestHandler<GestionarTramiteCaducidad,Guid>
{
    public Task<Guid> Handle(GestionarTramiteCaducidad solicitud, CancellationToken ct) => tramites.Ejecutar(solicitud,ct);
}
public sealed class ConsultarTramiteCaducidadHandler(ITramitesCaducidad tramites) : IRequestHandler<ConsultarTramiteCaducidad,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarTramiteCaducidad solicitud,CancellationToken ct) => tramites.Consultar(solicitud.Id,ct);
}
