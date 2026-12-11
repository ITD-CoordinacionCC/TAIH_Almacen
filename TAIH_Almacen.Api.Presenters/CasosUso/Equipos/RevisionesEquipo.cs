using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

public sealed record EquipoPendienteRevision(Guid EquipoId,string NumeroInventario,string Clave,string Nombre,
    string? Ubicacion,string EstadoOperativo,int Version,DateTimeOffset DevueltoEn,string? CondicionDevolucion);
public sealed record DictamenEquipo(Guid OperacionId,int Version,string Decision,string Motivo);
public sealed record ResultadoRevisionEquipo(Guid OperacionId,Guid EquipoId,string NumeroInventario,
    string Decision,string EstadoOperativo,bool BloqueadoRevision,int Version);
public interface IRevisionesEquipo
{
    Task<IReadOnlyList<EquipoPendienteRevision>> Listar(int desplazamiento,CancellationToken ct);
    Task<ResultadoRevisionEquipo> Registrar(Guid equipo,DictamenEquipo datos,Guid actor,CancellationToken ct);
}
public sealed record ListarEquiposPendientesRevision(int Desplazamiento) : IRequest<IReadOnlyList<EquipoPendienteRevision>>;
public sealed record RegistrarRevisionEquipo(Guid Equipo,DictamenEquipo Datos,Guid Actor) : IRequest<ResultadoRevisionEquipo>;
public sealed class ListarEquiposPendientesRevisionHandler(IRevisionesEquipo db)
    : IRequestHandler<ListarEquiposPendientesRevision,IReadOnlyList<EquipoPendienteRevision>>
{
    public Task<IReadOnlyList<EquipoPendienteRevision>> Handle(ListarEquiposPendientesRevision r,CancellationToken ct)=>db.Listar(r.Desplazamiento,ct);
}
public sealed class RegistrarRevisionEquipoHandler(IRevisionesEquipo db) : IRequestHandler<RegistrarRevisionEquipo,ResultadoRevisionEquipo>
{
    public Task<ResultadoRevisionEquipo> Handle(RegistrarRevisionEquipo r,CancellationToken ct)
    {
        if(r.Equipo==Guid.Empty||r.Actor==Guid.Empty||r.Datos is not {Version:>0} d||d.OperacionId==Guid.Empty
            ||d.Decision is not ("APTO" or "REQUIERE_MANTENIMIENTO")||string.IsNullOrWhiteSpace(d.Motivo)||d.Motivo.Length>1000)
            throw new PrestamoEquipoException("Indica operacion, version, dictamen y motivo validos.",400);
        return db.Registrar(r.Equipo,d,r.Actor,ct);
    }
}
