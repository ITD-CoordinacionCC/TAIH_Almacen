using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record RegistrarDevolucionInterna(Guid OperacionId, Guid PartidaSalidaId, Guid Operador,
    decimal Cantidad, string Condicion, string Motivo, string Resolucion) : IRequest<DevolucionInternaResultado?>;
public sealed record DevolucionInternaResultado(Guid DevolucionId, string FolioSalida,
    decimal Cantidad, decimal PendienteDeDevolver, string Resolucion);
public sealed class DevolucionInvalidaException(string mensaje) : Exception(mensaje);

public interface IRegistroDevolucionInterna
{
    Task<DevolucionInternaResultado?> Registrar(RegistrarDevolucionInterna devolucion, CancellationToken ct);
}

public sealed class RegistrarDevolucionInternaHandler(IRegistroDevolucionInterna registro)
    : IRequestHandler<RegistrarDevolucionInterna, DevolucionInternaResultado?>
{
    public Task<DevolucionInternaResultado?> Handle(RegistrarDevolucionInterna devolucion, CancellationToken ct)
        => registro.Registrar(devolucion, ct);
}