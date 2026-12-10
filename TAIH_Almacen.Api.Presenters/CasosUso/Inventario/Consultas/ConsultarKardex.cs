using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarKardex(Guid Articulo, Guid Ubicacion, Guid? Lote, DateTimeOffset Desde,
    DateTimeOffset Hasta) : IRequest<ResumenKardex>;
public sealed record ConsultarComprobante(long MovimientoId) : IRequest<JsonElement?>;
public sealed record MovimientoKardex(long Id, DateTimeOffset Fecha, string Tipo, decimal Cantidad,
    decimal SaldoResultante, string ReferenciaTipo, Guid ReferenciaId, long? CompensaId);
public sealed record ResumenKardex(decimal SaldoInicial, decimal Entradas, decimal Salidas, decimal Ajustes,
    decimal SaldoFinal, IReadOnlyList<MovimientoKardex> Movimientos);

public interface ILecturaKardex
{
    Task<ResumenKardex> Consultar(ConsultarKardex consulta, CancellationToken cancellationToken);
    Task<JsonElement?> Comprobante(long id, CancellationToken cancellationToken);
}

public sealed class KardexHandler(ILecturaKardex lectura) :
    IRequestHandler<ConsultarKardex, ResumenKardex>, IRequestHandler<ConsultarComprobante, JsonElement?>
{
    public Task<ResumenKardex> Handle(ConsultarKardex request, CancellationToken cancellationToken)
        => lectura.Consultar(request, cancellationToken);
    public Task<JsonElement?> Handle(ConsultarComprobante request, CancellationToken cancellationToken)
        => lectura.Comprobante(request.MovimientoId, cancellationToken);
}
