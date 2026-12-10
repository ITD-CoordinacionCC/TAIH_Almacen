using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

public sealed record ConsultarSeguimientoSolicitud(string Folio, Guid? AreaAutorizada)
    : IRequest<JsonElement?>;

public interface ILecturaSeguimientoSolicitud
{
    Task<JsonElement?> Consultar(ConsultarSeguimientoSolicitud consulta, CancellationToken ct);
}

public sealed class ConsultarSeguimientoSolicitudHandler(ILecturaSeguimientoSolicitud lectura)
    : IRequestHandler<ConsultarSeguimientoSolicitud, JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarSeguimientoSolicitud consulta, CancellationToken ct)
        => lectura.Consultar(consulta, ct);
}
public sealed record DescargarComprobanteSolicitud(string Folio, string FolioSalida, Guid? AreaAutorizada)
    : IRequest<JsonElement?>;

public interface ILecturaComprobanteSolicitud
{
    Task<JsonElement?> Consultar(DescargarComprobanteSolicitud consulta, CancellationToken ct);
}

public sealed class DescargarComprobanteSolicitudHandler(ILecturaComprobanteSolicitud lectura)
    : IRequestHandler<DescargarComprobanteSolicitud, JsonElement?>
{
    public Task<JsonElement?> Handle(DescargarComprobanteSolicitud consulta, CancellationToken ct)
        => lectura.Consultar(consulta, ct);
}