using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record PartidaSolicitud(string Clave, decimal Cantidad, string? ClavePresentacion = null);

public sealed record RecibirSolicitudInsumos(
    Guid BorradorId,
    Guid AreaSolicitanteId,
    string ModuloOrigen,
    Guid SolicitadoPor,
    string Prioridad,
    IReadOnlyList<PartidaSolicitud> Partidas, DateTimeOffset? RequeridaPara = null) : IRequest<ResultadoSolicitudInsumos>;

public enum EstadoSolicitudInsumos
{
    Creada,
    Existente,
    Invalida,
    AreaNoHabilitada,
    ArticulosNoDisponibles,
    Conflicto
}

public sealed record ResultadoSolicitudInsumos(
    EstadoSolicitudInsumos Estado,
    Guid? Id = null,
    string? Folio = null,
    string? Observacion = null);

public interface IRegistroSolicitudesInsumos
{
    Task<ResultadoSolicitudInsumos> Registrar(RecibirSolicitudInsumos solicitud, CancellationToken cancelacion);
}

public sealed class RecibirSolicitudInsumosHandler(IRegistroSolicitudesInsumos registro)
    : IRequestHandler<RecibirSolicitudInsumos, ResultadoSolicitudInsumos>
{
    public async Task<ResultadoSolicitudInsumos> Handle(RecibirSolicitudInsumos solicitud, CancellationToken cancelacion)
    {
        var observacion = Validar(solicitud);
        return observacion is null
            ? await registro.Registrar(solicitud, cancelacion)
            : new ResultadoSolicitudInsumos(EstadoSolicitudInsumos.Invalida, Observacion: observacion);
    }

    private static string? Validar(RecibirSolicitudInsumos solicitud)
    {
        if (solicitud.BorradorId == Guid.Empty || solicitud.AreaSolicitanteId == Guid.Empty ||
            solicitud.SolicitadoPor == Guid.Empty)
            return "El borrador, el área y el solicitante son obligatorios.";
        if (string.IsNullOrWhiteSpace(solicitud.ModuloOrigen) || solicitud.ModuloOrigen.Length > 10 ||
            solicitud.ModuloOrigen != solicitud.ModuloOrigen.Trim())
            return "El módulo de origen debe tener entre 1 y 10 caracteres y no incluir espacios externos.";
        if (solicitud.Prioridad is not ("NORMAL" or "URGENTE"))
            return "La prioridad debe ser NORMAL o URGENTE.";
        if (solicitud.Partidas is null || solicitud.Partidas.Count == 0)
            return "La solicitud debe incluir al menos una partida.";
        if (solicitud.Partidas.Any(p => string.IsNullOrWhiteSpace(p.Clave) || p.Clave.Length > 30 ||
            p.Clave != p.Clave.Trim() || p.Cantidad <= 0 ||
            p.Cantidad > 9999999999.99m || decimal.Round(p.Cantidad, 2) != p.Cantidad))
            return "Las partidas requieren claves válidas y cantidades positivas de hasta dos decimales.";
        if (solicitud.Partidas.Any(p => p.ClavePresentacion is { } clave &&
            (solicitud.ModuloOrigen is not ("FARMACIA" or "FAR") || string.IsNullOrWhiteSpace(clave) ||
             clave != clave.Trim() || clave.Length > 30 || decimal.Truncate(p.Cantidad) != p.Cantidad)))
            return "La presentacion de Farmacia requiere una clave valida y una cantidad entera de empaques.";

        if (solicitud.Partidas.Select(p => p.Clave).Distinct(StringComparer.Ordinal).Count() != solicitud.Partidas.Count)
            return "Cada artículo solo puede aparecer una vez en la solicitud.";
        return null;
    }
}
