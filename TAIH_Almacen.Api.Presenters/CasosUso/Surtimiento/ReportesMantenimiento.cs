using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento;

public sealed record FallaPiso(string FolioReferencia, string Habitacion, string Cama, string Equipo,
    string? NumeroInventario, string? FolioEntrega, string Descripcion, string Prioridad, Guid ReportadoPorUuid);

public sealed record ReporteMantenimiento(string Folio, string Estado, bool? EquipoDisponible, string? Resolucion);

public sealed record FallaPisoAbierta(string Folio, DateTime CreadoEn, FallaPiso Datos);
public sealed record ListarFallasPisoAbiertas(int Desplazamiento) : IRequest<IReadOnlyList<FallaPisoAbierta>>;

public sealed record RegistrarFallaPiso(Guid AreaId, FallaPiso Falla) : IRequest<ResultadoReporte>;
public sealed record ConsultarFallaPiso(Guid AreaId, string Folio) : IRequest<ReporteMantenimiento?>;
public sealed record ResolverFallaPiso(string Folio, Guid Responsable, bool EquipoDisponible, string Resolucion)
    : IRequest<ResultadoReporte>;

public enum EstadoOperacionReporte { Aplicada, Repetida, Invalida, NoEncontrada, Conflicto }
public sealed record ResultadoReporte(EstadoOperacionReporte Estado, ReporteMantenimiento? Reporte = null);

public interface IReportesMantenimiento
{
    Task<IReadOnlyList<FallaPisoAbierta>> ListarAbiertas(int desplazamiento, CancellationToken ct);
    Task<ResultadoReporte> Registrar(RegistrarFallaPiso comando, CancellationToken ct);
    Task<ReporteMantenimiento?> Consultar(ConsultarFallaPiso consulta, CancellationToken ct);
    Task<ResultadoReporte> Resolver(ResolverFallaPiso comando, CancellationToken ct);
}

public sealed class GestionReportesMantenimiento(IReportesMantenimiento repositorio) :
    IRequestHandler<ListarFallasPisoAbiertas, IReadOnlyList<FallaPisoAbierta>>,
    IRequestHandler<RegistrarFallaPiso, ResultadoReporte>,
    IRequestHandler<ConsultarFallaPiso, ReporteMantenimiento?>,
    IRequestHandler<ResolverFallaPiso, ResultadoReporte>
{
    public Task<IReadOnlyList<FallaPisoAbierta>> Handle(ListarFallasPisoAbiertas consulta, CancellationToken ct) =>
        repositorio.ListarAbiertas(consulta.Desplazamiento, ct);

    public Task<ResultadoReporte> Handle(RegistrarFallaPiso comando, CancellationToken ct)
    {
        var f = comando.Falla;
        if (comando.AreaId == Guid.Empty || f.ReportadoPorUuid == Guid.Empty ||
            !Valido(f.FolioReferencia, 80) || !Valido(f.Habitacion, 80) || !Valido(f.Cama, 80) ||
            !Valido(f.Equipo, 200) || !Valido(f.Descripcion, 2000) ||
            f.NumeroInventario?.Length > 80 || f.FolioEntrega?.Length > 80 ||
            f.Prioridad is not ("NORMAL" or "URGENTE"))
            return Task.FromResult(new ResultadoReporte(EstadoOperacionReporte.Invalida));

        return repositorio.Registrar(comando, ct);
    }

    public Task<ReporteMantenimiento?> Handle(ConsultarFallaPiso consulta, CancellationToken ct) =>
        repositorio.Consultar(consulta, ct);

    public Task<ResultadoReporte> Handle(ResolverFallaPiso comando, CancellationToken ct) =>
        comando.Responsable != Guid.Empty && Valido(comando.Resolucion, 2000)
            ? repositorio.Resolver(comando, ct)
            : Task.FromResult(new ResultadoReporte(EstadoOperacionReporte.Invalida));

    private static bool Valido(string? valor, int maximo) =>
        !string.IsNullOrWhiteSpace(valor) && valor.Length <= maximo;
}
