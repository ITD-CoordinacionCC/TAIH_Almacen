using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record ConfirmarDestinoRetiro(Guid PartidaSalidaId, decimal Localizada, decimal Utilizada,
    string Evidencia);
public sealed record GestionarRetiroLote(Guid LoteId, Guid Operador, ConfirmarDestinoRetiro? Confirmacion,
    string? EvidenciaCierre) : IRequest<SeguimientoRetiroLote?>;
public sealed record DestinoRetiroLote(Guid PartidaSalidaId, string FolioSalida, Guid? AreaId,
    decimal Enviada, decimal Localizada, decimal Recuperada, decimal Utilizada, decimal Pendiente);
public sealed record SeguimientoRetiroLote(Guid LoteId, string Estado, IReadOnlyList<DestinoRetiroLote> Destinos);
public sealed class RetiroInvalidoException(string mensaje) : Exception(mensaje);

public interface ISeguimientoRetiroLote
{
    Task<SeguimientoRetiroLote?> Gestionar(GestionarRetiroLote gestion, CancellationToken ct);
}

public sealed class GestionarRetiroLoteHandler(ISeguimientoRetiroLote seguimiento)
    : IRequestHandler<GestionarRetiroLote, SeguimientoRetiroLote?>
{
    public Task<SeguimientoRetiroLote?> Handle(GestionarRetiroLote gestion, CancellationToken ct)
        => seguimiento.Gestionar(gestion, ct);
}