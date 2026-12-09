using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public enum DecisionSolicitudInsumos { Aprobar, Rechazar, Devolver }

public sealed record PartidaEvaluada(string Clave, decimal CantidadAutorizada, string? Motivo);

public sealed record EvaluarSolicitudInsumos(
    Guid SolicitudId,
    Guid ResueltoPor,
    DecisionSolicitudInsumos Decision,
    string? MotivoGeneral,
    IReadOnlyList<PartidaEvaluada>? Partidas) : IRequest<ResultadoEvaluacionSolicitud>;

public enum EstadoEvaluacionSolicitud
{
    Aplicada,
    Invalida,
    NoEncontrada,
    EstadoNoPermiteEvaluar,
    ConflictoDeFunciones
}

public sealed record ResultadoEvaluacionSolicitud(
    EstadoEvaluacionSolicitud Estado,
    Guid? SolicitudId = null,
    string? Folio = null,
    string? Observacion = null);

public interface IEvaluacionSolicitudesInsumos
{
    Task<ResultadoEvaluacionSolicitud> Evaluar(EvaluarSolicitudInsumos comando, CancellationToken cancelacion);
}

public sealed class EvaluarSolicitudInsumosHandler(IEvaluacionSolicitudesInsumos evaluacion)
    : IRequestHandler<EvaluarSolicitudInsumos, ResultadoEvaluacionSolicitud>
{
    public Task<ResultadoEvaluacionSolicitud> Handle(EvaluarSolicitudInsumos comando, CancellationToken cancelacion)
    {
        var observacion = Validar(comando);
        return observacion is null
            ? evaluacion.Evaluar(comando, cancelacion)
            : Task.FromResult(new ResultadoEvaluacionSolicitud(EstadoEvaluacionSolicitud.Invalida,
                Observacion: observacion));
    }

    private static string? Validar(EvaluarSolicitudInsumos comando)
    {
        if (comando.SolicitudId == Guid.Empty || comando.ResueltoPor == Guid.Empty)
            return "La solicitud y quien resuelve son obligatorios.";
        if (!Enum.IsDefined(comando.Decision))
            return "La decisión no es válida.";
        if (comando.Decision is DecisionSolicitudInsumos.Rechazar or DecisionSolicitudInsumos.Devolver)
        {
            if (string.IsNullOrWhiteSpace(comando.MotivoGeneral))
                return "El rechazo o devolución requiere un motivo.";
            if (comando.MotivoGeneral.Length > 1000)
                return "El motivo no puede superar 1000 caracteres.";
            if (comando.Partidas is { Count: > 0 })
                return "El rechazo o devolución se aplica a la solicitud completa.";
            return null;
        }
        if (comando.Partidas is null || comando.Partidas.Count == 0)
            return "La autorización requiere una decisión por cada partida.";
        if (comando.Partidas.Any(p => string.IsNullOrWhiteSpace(p.Clave) || p.Clave.Length > 30 ||
            p.Clave != p.Clave.Trim() || p.CantidadAutorizada < 0 ||
            p.CantidadAutorizada > 9999999999.99m || decimal.Round(p.CantidadAutorizada, 2) != p.CantidadAutorizada ||
            p.Motivo is { Length: > 1000 }))
            return "Las partidas contienen claves, cantidades o motivos inválidos.";
        if (comando.Partidas.Select(p => p.Clave).Distinct(StringComparer.Ordinal).Count() != comando.Partidas.Count)
            return "Cada artículo debe evaluarse una sola vez.";
        return null;
    }
}
