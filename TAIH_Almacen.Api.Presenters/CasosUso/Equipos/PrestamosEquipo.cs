using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

public sealed record ReceptorEquipo(string Nombre, string Relacion);
public sealed record IndicacionEquipo(Guid PersonalUuid, string Referencia);
public sealed record PartidaEquipo(string ClaveEquipo, int Cantidad);
public sealed record SolicitudEquipo(string FolioReferencia, Guid PacienteUuid, DateTimeOffset FechaRequerida,
    IndicacionEquipo IndicacionClinica, ReceptorEquipo ReceptorPrevisto, IReadOnlyList<PartidaEquipo> Partidas);
public sealed record EvaluacionEquipo(Guid OperacionId, string Decision, string Motivo, IReadOnlyList<PartidaEquipo> Partidas);
public sealed record EntregaEquipo(Guid OperacionId, IReadOnlyList<Guid> Equipos, ReceptorEquipo ReceptorReal,
    DateTimeOffset FechaPrevistaDevolucion);
public sealed record PiezaDevuelta(Guid EquipoId, Guid UbicacionId, string Condicion, string Observacion);
public sealed record DevolucionEquipo(Guid OperacionId, IReadOnlyList<PiezaDevuelta> Equipos);
public sealed record CancelacionEquipo(Guid OperacionId, string Motivo);
public sealed record PiezaPrestada(Guid EquipoId, string NumeroInventario, string ClaveEquipo,
    DateTimeOffset? EntregadoEn, DateTimeOffset FechaPrevistaDevolucion, DateTimeOffset? DevueltoEn,
    string? CondicionDevolucion)
{
    public ReceptorEquipo? ReceptorReal { get; init; }
}
public sealed record SeguimientoPartidaEquipo(string ClaveEquipo, int Solicitada, int Autorizada,
    int Entregada, int Pendiente, int Devuelta)
{
    public string? Nombre { get; init; }
}
public sealed record ReservaPiezaEquipo(Guid EquipoId,string NumeroInventario,string ClaveEquipo);
public sealed record SeguimientoEquipo(Guid SolicitudId, string FolioSolicitud, string FolioReferencia,
    Guid PacienteUuid, string Estado, string? Motivo, DateTimeOffset FechaRequerida,
    IReadOnlyList<SeguimientoPartidaEquipo> Partidas, IReadOnlyList<PiezaPrestada> Equipos,
    IReadOnlyList<ReservaPiezaEquipo> Reservas)
{
    public ReceptorEquipo? ReceptorPrevisto { get; init; }
}
public sealed record CreacionEquipo(SeguimientoEquipo Solicitud, bool Creada);
public sealed class PrestamoEquipoException(string mensaje, int estado = 409) : Exception(mensaje)
{
    public int Estado { get; } = estado;
}

public interface IPrestamosEquipo
{
    Task<CreacionEquipo> Crear(SolicitudEquipo datos, Guid area, Guid actor, CancellationToken ct);
    Task<SeguimientoEquipo?> Consultar(string folio, Guid? area, CancellationToken ct);
    Task<SeguimientoEquipo> Evaluar(string folio, EvaluacionEquipo datos, Guid actor, CancellationToken ct);
    Task<SeguimientoEquipo> Entregar(string folio, EntregaEquipo datos, Guid actor, CancellationToken ct);
    Task<SeguimientoEquipo> Devolver(string folio, DevolucionEquipo datos, Guid actor, CancellationToken ct);
    Task<SeguimientoEquipo> Cancelar(string folio, CancelacionEquipo datos, Guid? area, Guid actor, CancellationToken ct);
}
public sealed record CrearSolicitudEquipo(SolicitudEquipo Datos, Guid Area, Guid Actor) : IRequest<CreacionEquipo>;
public sealed record ConsultarSolicitudEquipo(string Folio, Guid? Area) : IRequest<SeguimientoEquipo?>;
public sealed record EvaluarSolicitudEquipo(string Folio, EvaluacionEquipo Datos, Guid Actor) : IRequest<SeguimientoEquipo>;
public sealed record EntregarSolicitudEquipo(string Folio, EntregaEquipo Datos, Guid Actor) : IRequest<SeguimientoEquipo>;
public sealed record DevolverSolicitudEquipo(string Folio, DevolucionEquipo Datos, Guid Actor) : IRequest<SeguimientoEquipo>;
public sealed record CancelarSolicitudEquipo(string Folio, CancelacionEquipo Datos, Guid? Area, Guid Actor) : IRequest<SeguimientoEquipo>;
public sealed class CrearSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<CrearSolicitudEquipo, CreacionEquipo>
{
    public Task<CreacionEquipo> Handle(CrearSolicitudEquipo r, CancellationToken ct) => db.Crear(r.Datos,r.Area,r.Actor,ct);
}
public sealed class ConsultarSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<ConsultarSolicitudEquipo, SeguimientoEquipo?>
{
    public Task<SeguimientoEquipo?> Handle(ConsultarSolicitudEquipo r, CancellationToken ct) => db.Consultar(r.Folio,r.Area,ct);
}
public sealed class EvaluarSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<EvaluarSolicitudEquipo, SeguimientoEquipo>
{
    public Task<SeguimientoEquipo> Handle(EvaluarSolicitudEquipo r, CancellationToken ct) => db.Evaluar(r.Folio,r.Datos,r.Actor,ct);
}
public sealed class EntregarSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<EntregarSolicitudEquipo, SeguimientoEquipo>
{
    public Task<SeguimientoEquipo> Handle(EntregarSolicitudEquipo r, CancellationToken ct) => db.Entregar(r.Folio,r.Datos,r.Actor,ct);
}
public sealed class DevolverSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<DevolverSolicitudEquipo, SeguimientoEquipo>
{
    public Task<SeguimientoEquipo> Handle(DevolverSolicitudEquipo r, CancellationToken ct) => db.Devolver(r.Folio,r.Datos,r.Actor,ct);
}
public sealed class CancelarSolicitudEquipoHandler(IPrestamosEquipo db) : IRequestHandler<CancelarSolicitudEquipo, SeguimientoEquipo>
{
    public Task<SeguimientoEquipo> Handle(CancelarSolicitudEquipo r, CancellationToken ct) => db.Cancelar(r.Folio,r.Datos,r.Area,r.Actor,ct);
}
