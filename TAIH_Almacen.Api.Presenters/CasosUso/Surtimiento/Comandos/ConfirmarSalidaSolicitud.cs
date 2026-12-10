using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record LineaDespacho(Guid ExistenciaId, decimal Cantidad, Guid? PresentacionId = null);
public sealed record EmpaqueDespachado(Guid ExistenciaId, string Presentacion, decimal Empaques,
    decimal UnidadesPorEmpaque, decimal UnidadesBase);
public sealed record ConfirmarSalidaSolicitud(Guid SolicitudId, Guid OperacionId, Guid OperadorId,
    IReadOnlyList<LineaDespacho> Lineas) : IRequest<ComprobanteDespacho?>;
public sealed record ComprobanteDespacho(Guid SalidaId, string Folio, Guid DestinoId,
    DateTime Fecha, decimal Despachado, decimal Pendiente, IReadOnlyList<EmpaqueDespachado>? Empaques = null);

public sealed class DespachoInvalidoException(string mensaje) : Exception(mensaje);

public interface IConfirmacionSalidaSolicitud
{
    Task<ComprobanteDespacho?> Confirmar(ConfirmarSalidaSolicitud despacho, CancellationToken ct);
}

public sealed class ConfirmarSalidaSolicitudHandler(IConfirmacionSalidaSolicitud salidas)
    : IRequestHandler<ConfirmarSalidaSolicitud, ComprobanteDespacho?>
{
    public Task<ComprobanteDespacho?> Handle(ConfirmarSalidaSolicitud despacho, CancellationToken ct)
        => salidas.Confirmar(despacho, ct);
}