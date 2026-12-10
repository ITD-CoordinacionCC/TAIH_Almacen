using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record ReservarSolicitud(Guid SolicitudId, Guid OperadorId) : IRequest<ResultadoReserva>;
public sealed record PartidaReservada(Guid ArticuloId, decimal Reservada, decimal Pendiente);
public sealed record ResultadoReserva(string? Folio, DateTime? RequeridaPara,
    bool PuedeReservar, IReadOnlyList<PartidaReservada> Partidas);

public interface IReservaSolicitud
{
    Task<ResultadoReserva> Reservar(ReservarSolicitud solicitud, CancellationToken ct);
}

public sealed class ReservarSolicitudHandler(IReservaSolicitud reservas)
    : IRequestHandler<ReservarSolicitud, ResultadoReserva>
{
    public Task<ResultadoReserva> Handle(ReservarSolicitud solicitud, CancellationToken ct)
        => reservas.Reservar(solicitud, ct);
}