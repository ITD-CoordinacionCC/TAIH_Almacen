using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;

public sealed record EventoBitacora(long Id, string? Folio, string? FolioRelacionado, string Entidad, Guid EntidadId,
    string Accion, Guid? Actor, DateTimeOffset? Fecha, JsonElement? Detalle, long? AntecedenteId);
public sealed record ConsultarBitacora(string? Folio, Guid? Actor, DateTimeOffset? Desde, DateTimeOffset? Hasta,
    int Limite, int Desplazamiento) : IRequest<IReadOnlyList<EventoBitacora>>;
public sealed record ReportarAdjuntoFaltante(long Evento, Guid Operacion, string Referencia, Guid Actor) : IRequest<long>;

public interface ILecturaBitacora
{
    Task<IReadOnlyList<EventoBitacora>> Consultar(ConsultarBitacora consulta, CancellationToken cancellationToken);
}
public interface IRegistroIncidenciasAuditoria
{
    Task<long> Reportar(ReportarAdjuntoFaltante reporte, CancellationToken cancellationToken);
}

public sealed class ConsultarBitacoraHandler(ILecturaBitacora lectura) : IRequestHandler<ConsultarBitacora,IReadOnlyList<EventoBitacora>>
{
    public Task<IReadOnlyList<EventoBitacora>> Handle(ConsultarBitacora request, CancellationToken cancellationToken)
        => lectura.Consultar(request, cancellationToken);
}
public sealed class ReportarAdjuntoFaltanteHandler(IRegistroIncidenciasAuditoria registro) : IRequestHandler<ReportarAdjuntoFaltante,long>
{
    public Task<long> Handle(ReportarAdjuntoFaltante request, CancellationToken cancellationToken)
        => registro.Reportar(request, cancellationToken);
}
