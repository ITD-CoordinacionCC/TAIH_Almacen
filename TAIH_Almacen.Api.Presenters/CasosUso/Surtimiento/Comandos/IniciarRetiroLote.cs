using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record IniciarRetiroLote(Guid LoteId, Guid Operador, string Motivo) : IRequest<RetiroLote?>;
public sealed record RetiroLote(Guid LoteId, string Lote, decimal Retenido, decimal ReservasLiberadas,
    JsonElement Trazabilidad);

public interface IRetiroLote
{
    Task<RetiroLote?> Iniciar(IniciarRetiroLote retiro, CancellationToken ct);
}

public sealed class IniciarRetiroLoteHandler(IRetiroLote registro) : IRequestHandler<IniciarRetiroLote, RetiroLote?>
{
    public Task<RetiroLote?> Handle(IniciarRetiroLote retiro, CancellationToken ct) => registro.Iniciar(retiro, ct);
}