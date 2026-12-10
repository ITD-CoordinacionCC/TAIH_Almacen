using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record VinculoConsumo(Guid EventoId,string Grupo);
public sealed record DatosDemanda(string Origen,string Unidad,string Definicion,string ZonaHoraria,int? TotalInformado,
    int? Derechohabientes,int? NoDerechohabientes,int? Pendientes,IReadOnlyList<VinculoConsumo> Vinculos);
public sealed record ImportarDemanda(Guid Tipo,DateOnly Desde,DateOnly Hasta,int Version,DatosDemanda Datos,Guid Actor) : IRequest<Guid>;
public sealed record PublicarDemanda(Guid Corte,Guid Actor) : IRequest<Guid>;
public sealed record ConsultarCorte(Guid Id) : IRequest<JsonElement?>;
public sealed record ConsultarCoberturaGrupos(Guid Servicio,DateOnly Desde,DateOnly Hasta) : IRequest<IReadOnlyList<JsonElement>>;

public interface IEscrituraDemanda
{
    Task<Guid> Importar(ImportarDemanda comando,CancellationToken cancellationToken);
    Task<Guid> Publicar(PublicarDemanda comando,CancellationToken cancellationToken);
}
public interface ILecturaDemanda
{
    Task<JsonElement?> Obtener(Guid corte,CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> Consultar(ConsultarCoberturaGrupos consulta,CancellationToken cancellationToken);
}
public sealed class ImportarDemandaHandler(IEscrituraDemanda escritura) : IRequestHandler<ImportarDemanda,Guid>
{
    public Task<Guid> Handle(ImportarDemanda request,CancellationToken cancellationToken) => escritura.Importar(request,cancellationToken);
}
public sealed class PublicarDemandaHandler(IEscrituraDemanda escritura) : IRequestHandler<PublicarDemanda,Guid>
{
    public Task<Guid> Handle(PublicarDemanda request,CancellationToken cancellationToken) => escritura.Publicar(request,cancellationToken);
}
public sealed class ConsultarCorteHandler(ILecturaDemanda lectura) : IRequestHandler<ConsultarCorte,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarCorte request,CancellationToken cancellationToken) => lectura.Obtener(request.Id,cancellationToken);
}
public sealed class ConsultarCoberturaGruposHandler(ILecturaDemanda lectura) : IRequestHandler<ConsultarCoberturaGrupos,IReadOnlyList<JsonElement>>
{
    public Task<IReadOnlyList<JsonElement>> Handle(ConsultarCoberturaGrupos request,CancellationToken cancellationToken) => lectura.Consultar(request,cancellationToken);
}
