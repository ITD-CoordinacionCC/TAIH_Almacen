using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record PartidaRecibidaTransferencia(Guid ArticuloId, Guid? LoteId,
    decimal CantidadAceptada, string? Observacion);
public sealed record RecibirTransferencia(Guid TransferenciaId, Guid Operador,
    IReadOnlyList<PartidaRecibidaTransferencia> Partidas) : IRequest<ResultadoRecepcionTransferencia?>;
public sealed record DiferenciaTransferencia(Guid ArticuloId, Guid? LoteId,
    decimal Enviada, decimal Aceptada, decimal Diferencia, string? Observacion);
public sealed record ResultadoRecepcionTransferencia(string Folio, string Estado,
    IReadOnlyList<DiferenciaTransferencia> Partidas);

public interface IRecepcionTransferencia
{
    Task<ResultadoRecepcionTransferencia?> Recibir(RecibirTransferencia recepcion, CancellationToken ct);
}

public sealed class RecibirTransferenciaHandler(IRecepcionTransferencia registro)
    : IRequestHandler<RecibirTransferencia, ResultadoRecepcionTransferencia?>
{
    public Task<ResultadoRecepcionTransferencia?> Handle(RecibirTransferencia recepcion, CancellationToken ct)
        => registro.Recibir(recepcion, ct);
}