using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record ReportarMerma(Guid OperacionId, Guid ExistenciaId, Guid? ConteoDetalleId,
    Guid Operador, decimal Cantidad, string Causa, string Observacion) : IRequest<MermaReportada?>;
public sealed record MermaReportada(Guid Id, string Folio, Guid? ConteoDetalleId, decimal CantidadRetenida,
    string Estado);
public sealed class MermaInvalidaException(string mensaje) : Exception(mensaje);

public interface IRegistroMerma
{
    Task<MermaReportada?> Reportar(ReportarMerma reporte, CancellationToken ct);
}

public sealed class ReportarMermaHandler(IRegistroMerma registro) : IRequestHandler<ReportarMerma, MermaReportada?>
{
    public Task<MermaReportada?> Handle(ReportarMerma reporte, CancellationToken ct)
        => registro.Reportar(reporte, ct);
}