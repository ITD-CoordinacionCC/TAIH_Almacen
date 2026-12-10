using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario;

public sealed record MedicionResguardo(Guid UbicacionId, decimal? Temperatura, decimal? Humedad,
    bool? LimpiezaConforme, bool? SeguridadConforme, bool? EquipoDisponible, string? Observacion, string? Evidencia);
public sealed record RegistrarInspeccion(MedicionResguardo Datos, Guid Responsable) : IRequest<Guid>;
public sealed record ConsultarInspeccion(Guid Id) : IRequest<JsonElement?>;
public interface IInspecciones
{
    Task<Guid> Registrar(RegistrarInspeccion solicitud, CancellationToken ct);
    Task<JsonElement?> Consultar(ConsultarInspeccion solicitud, CancellationToken ct);
}
public sealed class InspeccionesHandler(IInspecciones datos) : IRequestHandler<RegistrarInspeccion,Guid>, IRequestHandler<ConsultarInspeccion,JsonElement?>
{
    public Task<Guid> Handle(RegistrarInspeccion solicitud, CancellationToken ct) => datos.Registrar(solicitud, ct);
    public Task<JsonElement?> Handle(ConsultarInspeccion solicitud, CancellationToken ct) => datos.Consultar(solicitud, ct);
}
