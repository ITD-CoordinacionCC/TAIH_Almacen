using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarComprobanteRecepcion(Guid RecepcionId) : IRequest<ComprobanteRecepcion?>;
public sealed record MovimientoRecepcion(long Id, Guid DetalleId, Guid ArticuloId, Guid? LoteId,
    Guid UbicacionId, decimal Cantidad, decimal SaldoResultante);
public sealed record ComprobanteRecepcion(Guid RecepcionId, string Folio, Guid OperacionId,
    Guid ConfirmadoPor, DateTimeOffset ConfirmadoEn, IReadOnlyList<MovimientoRecepcion> Movimientos);

public sealed class ConsultarComprobanteRecepcionHandler(ILecturaRecepciones recepciones)
    : IRequestHandler<ConsultarComprobanteRecepcion, ComprobanteRecepcion?>
{
    public Task<ComprobanteRecepcion?> Handle(ConsultarComprobanteRecepcion consulta, CancellationToken cancelacion)
        => recepciones.ConsultarComprobante(consulta, cancelacion);
}
