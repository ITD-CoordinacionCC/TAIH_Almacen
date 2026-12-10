using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record CambiarReservaSolicitud(string Folio, Guid Operador, bool Cancelar,
    DateTimeOffset? NuevaFecha, string Motivo) : IRequest<ResultadoCambioReserva?>;
public sealed record SaldoCambioReserva(Guid ArticuloId, decimal Surtida, decimal Reservada, decimal Faltante);
public sealed record ResultadoCambioReserva(string Folio, string Estado, bool Aplicado,
    decimal Liberada, IReadOnlyList<SaldoCambioReserva> Partidas);

public interface ICambioReservaSolicitud
{
    Task<ResultadoCambioReserva?> Aplicar(CambiarReservaSolicitud cambio, CancellationToken ct);
}

public sealed class CambiarReservaSolicitudHandler(ICambioReservaSolicitud reservas)
    : IRequestHandler<CambiarReservaSolicitud, ResultadoCambioReserva?>
{
    public Task<ResultadoCambioReserva?> Handle(CambiarReservaSolicitud cambio, CancellationToken ct)
        => reservas.Aplicar(cambio, ct);
}