using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record PartidaTransferencia(Guid ExistenciaId, decimal Cantidad);
public sealed record PrepararTransferencia(Guid OperacionId, Guid OrigenId, Guid DestinoId,
    DateTimeOffset VigenteHasta, Guid Operador, IReadOnlyList<PartidaTransferencia> Partidas)
    : IRequest<ResultadoTransferencia>;
public sealed record DespacharTransferencia(Guid TransferenciaId, Guid Operador)
    : IRequest<ResultadoTransferencia?>;
public sealed record ResultadoTransferencia(Guid Id, string Folio, string Estado);
public sealed class TransferenciaInvalidaException(string mensaje) : Exception(mensaje);

public interface ITransferenciaInterna
{
    Task<ResultadoTransferencia> Preparar(PrepararTransferencia solicitud, CancellationToken ct);
    Task<ResultadoTransferencia?> Despachar(DespacharTransferencia solicitud, CancellationToken ct);
}

public sealed class TransferenciaInternaHandler(ITransferenciaInterna registro)
    : IRequestHandler<PrepararTransferencia, ResultadoTransferencia>,
      IRequestHandler<DespacharTransferencia, ResultadoTransferencia?>
{
    public Task<ResultadoTransferencia> Handle(PrepararTransferencia solicitud, CancellationToken ct)
        => registro.Preparar(solicitud, ct);

    public Task<ResultadoTransferencia?> Handle(DespacharTransferencia solicitud, CancellationToken ct)
        => registro.Despachar(solicitud, ct);
}