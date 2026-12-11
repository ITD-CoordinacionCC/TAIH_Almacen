using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

public sealed record ResumenPrestamo(string FolioSolicitud,string FolioReferencia,string Estado,string Area,
    DateTimeOffset FechaRequerida,DateTimeOffset CreadaEn,int PendienteEntrega,int PendienteDevolucion,bool Vencido);
public sealed record BandejaEquipos(IReadOnlyList<ResumenPrestamo> Solicitudes,int Pagina,bool HayMas);
public sealed record UbicacionRetorno(Guid Id,string Clave,string? Descripcion,string Condicion);
public sealed record ListarPrestamos(string Estado,string? Busqueda,int Pagina,int Tamano,Guid? AreaAutorizada)
    : IRequest<BandejaEquipos>;
public sealed record ConsultarUbicacionesRetorno : IRequest<IReadOnlyList<UbicacionRetorno>>;
public interface ILecturaBandejaEquipos
{
    Task<BandejaEquipos> Listar(ListarPrestamos consulta,CancellationToken ct);
    Task<IReadOnlyList<UbicacionRetorno>> Ubicaciones(CancellationToken ct);
}
public sealed class ListarPrestamosHandler(ILecturaBandejaEquipos lectura) : IRequestHandler<ListarPrestamos,BandejaEquipos>
{
    public Task<BandejaEquipos> Handle(ListarPrestamos consulta,CancellationToken ct)=>lectura.Listar(consulta,ct);
}
public sealed class ConsultarUbicacionesRetornoHandler(ILecturaBandejaEquipos lectura)
    : IRequestHandler<ConsultarUbicacionesRetorno,IReadOnlyList<UbicacionRetorno>>
{
    public Task<IReadOnlyList<UbicacionRetorno>> Handle(ConsultarUbicacionesRetorno consulta,CancellationToken ct)=>lectura.Ubicaciones(ct);
}
