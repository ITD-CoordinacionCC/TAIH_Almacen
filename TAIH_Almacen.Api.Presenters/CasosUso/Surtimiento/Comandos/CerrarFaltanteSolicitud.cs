using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record CerrarFaltanteSolicitud(Guid SolicitudId, Guid PartidaId, Guid OperadorId, string Motivo)
    : IRequest<JsonElement?>;

public interface ICierreFaltanteSolicitud
{
    Task<JsonElement?> Cerrar(CerrarFaltanteSolicitud solicitud, CancellationToken ct);
}

public sealed class CerrarFaltanteSolicitudHandler(ICierreFaltanteSolicitud cierre)
    : IRequestHandler<CerrarFaltanteSolicitud, JsonElement?>
{
    public Task<JsonElement?> Handle(CerrarFaltanteSolicitud solicitud, CancellationToken ct)
        => cierre.Cerrar(solicitud, ct);
}