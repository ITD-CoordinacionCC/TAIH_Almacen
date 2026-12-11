using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

public sealed record ResumenSolicitud(Guid Id,string Folio,string Estado,string Prioridad,string Area,
    string ModuloOrigen,DateTimeOffset SolicitadoEn,DateTimeOffset? RequeridaPara,int Partidas);
public sealed record BandejaSolicitudes(IReadOnlyList<ResumenSolicitud> Solicitudes,int Pagina,bool HayMas);
public sealed record ListarSolicitudes(string Estado,string? Busqueda,int Pagina,int Tamano,Guid? AreaAutorizada)
    : IRequest<BandejaSolicitudes>;
public interface ILecturaBandejaSolicitudes
{
    Task<BandejaSolicitudes> Consultar(ListarSolicitudes consulta,CancellationToken ct);
}
public sealed class ListarSolicitudesHandler(ILecturaBandejaSolicitudes lectura)
    : IRequestHandler<ListarSolicitudes,BandejaSolicitudes>
{
    public Task<BandejaSolicitudes> Handle(ListarSolicitudes consulta,CancellationToken ct)=>lectura.Consultar(consulta,ct);
}
