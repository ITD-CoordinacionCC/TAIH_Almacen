using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record PartidaAcuse(Guid PartidaSalidaId, decimal Aceptada, decimal Rechazada, string? Motivo);
public sealed record ConfirmarAcuseSalida(string FolioSalida, Guid AreaId, Guid Receptor,
    IReadOnlyList<PartidaAcuse> Partidas) : IRequest<ResultadoAcuse?>;
public sealed record ResultadoAcuse(string FolioSalida, DateTime RecibidoEn, decimal Aceptada, decimal Rechazada);
public sealed class AcuseInvalidoException(string mensaje) : Exception(mensaje);

public interface IAcuseSalida
{
    Task<ResultadoAcuse?> Confirmar(ConfirmarAcuseSalida acuse, CancellationToken ct);
}

public sealed class ConfirmarAcuseSalidaHandler(IAcuseSalida registro) : IRequestHandler<ConfirmarAcuseSalida, ResultadoAcuse?>
{
    public Task<ResultadoAcuse?> Handle(ConfirmarAcuseSalida acuse, CancellationToken ct)
        => registro.Confirmar(acuse, ct);
}