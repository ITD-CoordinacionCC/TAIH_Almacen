using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

public sealed record ConsultarFaltantesSolicitud(Guid SolicitudId) : IRequest<FaltantesSolicitud?>;
public sealed record FaltanteSolicitud(Guid ArticuloId, decimal Autorizada, decimal Surtida, decimal Pendiente, Guid PartidaId = default);
public sealed record FaltantesSolicitud(string Folio, string Estado, IReadOnlyList<FaltanteSolicitud> Partidas);

public interface ILecturaFaltantesSolicitud
{
    Task<FaltantesSolicitud?> Consultar(Guid solicitudId, CancellationToken ct);
}

public sealed class ConsultarFaltantesSolicitudHandler(ILecturaFaltantesSolicitud lectura)
    : IRequestHandler<ConsultarFaltantesSolicitud, FaltantesSolicitud?>
{
    public Task<FaltantesSolicitud?> Handle(ConsultarFaltantesSolicitud consulta, CancellationToken ct)
        => lectura.Consultar(consulta.SolicitudId, ct);
}