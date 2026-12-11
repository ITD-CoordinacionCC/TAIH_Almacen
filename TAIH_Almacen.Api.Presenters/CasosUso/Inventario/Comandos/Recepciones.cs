using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record PartidaRecepcion(Guid Id, Guid ArticuloId, string? Lote, DateOnly? Caducidad, decimal Recibida,
    string Condicion, Guid? UbicacionDestinoId, string? Observaciones, bool RequiereAceptacionTecnica);
public sealed record RegistrarRecepcion(Guid Id, string Folio, Guid ProveedorId, string Documento, string? Orden,
    Guid? EntregaId, Guid UsuarioId, IReadOnlyList<PartidaRecepcion> Partidas) : IRequest<Guid>;
public sealed record RegistrarDictamen(Guid RecepcionId, Guid DetalleId, Guid UsuarioId, string Resultado,
    string? Observacion, string? Evidencia) : IRequest;

public sealed record ValidacionPartida(Guid DetalleId, decimal Aceptada, decimal Rechazada, decimal Retenida, string? Motivo, string? Disposicion);
public sealed record ValidarRecepcion(Guid RecepcionId, Guid UsuarioId, IReadOnlyList<ValidacionPartida> Partidas) : IRequest;
public sealed record ConfirmarRecepcion(Guid RecepcionId, Guid OperacionId, Guid UsuarioId) : IRequest<Guid>;

public sealed record PartidaTraslado(Guid DetalleId, decimal Recibida, Guid UbicacionId, string Condicion, bool RequiereAceptacionTecnica);
public sealed record ImportarTransferencia(Guid TransferenciaId, string FolioRecepcion, Guid UsuarioId,
    IReadOnlyList<PartidaTraslado> Partidas) : IRequest<Guid>;
public sealed class ImportarTransferenciaHandler(IEscrituraRecepciones recepciones) : IRequestHandler<ImportarTransferencia, Guid>
{
    public Task<Guid> Handle(ImportarTransferencia comando, CancellationToken cancelacion)
        => recepciones.Importar(comando, cancelacion);
}

public interface IEscrituraRecepciones
{
    Task<RecepcionRegistrada> RegistrarAutomaticamente(RegistrarRecepcion comando, CancellationToken cancelacion);
    Task<Guid> Importar(ImportarTransferencia comando, CancellationToken cancelacion);
    Task<Guid> Registrar(RegistrarRecepcion comando, CancellationToken cancelacion);
    Task Dictaminar(RegistrarDictamen comando, CancellationToken cancelacion);
    Task Validar(ValidarRecepcion comando, CancellationToken cancelacion);
    Task<Guid> Confirmar(ConfirmarRecepcion comando, CancellationToken cancelacion);
}
public sealed record RecepcionRegistrada(Guid Id, IReadOnlyList<Guid> Partidas);
public sealed record RegistrarRecepcionAutomatica(RegistrarRecepcion Datos) : IRequest<RecepcionRegistrada>;
public sealed class RegistrarRecepcionAutomaticaHandler(IEscrituraRecepciones recepciones)
    : IRequestHandler<RegistrarRecepcionAutomatica, RecepcionRegistrada>
{
    public Task<RecepcionRegistrada> Handle(RegistrarRecepcionAutomatica request, CancellationToken cancellationToken)
        => recepciones.RegistrarAutomaticamente(request.Datos, cancellationToken);
}
public sealed class ValidarRecepcionHandler(IEscrituraRecepciones recepciones) : IRequestHandler<ValidarRecepcion>
{
    public Task Handle(ValidarRecepcion comando, CancellationToken cancelacion) => recepciones.Validar(comando, cancelacion);
}
public sealed class ConfirmarRecepcionHandler(IEscrituraRecepciones recepciones) : IRequestHandler<ConfirmarRecepcion, Guid>
{
    public Task<Guid> Handle(ConfirmarRecepcion comando, CancellationToken cancelacion) => recepciones.Confirmar(comando, cancelacion);
}

public sealed class RegistrarRecepcionHandler(IEscrituraRecepciones recepciones) : IRequestHandler<RegistrarRecepcion, Guid>
{
    public Task<Guid> Handle(RegistrarRecepcion comando, CancellationToken cancelacion) => recepciones.Registrar(comando, cancelacion);
}
public sealed class RegistrarDictamenHandler(IEscrituraRecepciones recepciones) : IRequestHandler<RegistrarDictamen>
{
    public Task Handle(RegistrarDictamen comando, CancellationToken cancelacion) => recepciones.Dictaminar(comando, cancelacion);
}
