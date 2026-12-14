namespace TAIH_Almacen.Api.Domain.Politicas;

public sealed record CantidadPartidaEvaluada(decimal Solicitada, decimal Autorizada, string? Motivo, string? UnidadBase = null);

public static class PoliticaAutorizacionSolicitud
{
    public static string? Validar(IReadOnlyList<CantidadPartidaEvaluada> partidas)
    {
        if (partidas.Count == 0)
            return "La solicitud no tiene partidas.";
        if (partidas.Any(p => string.Equals(p.UnidadBase, "PZA", StringComparison.OrdinalIgnoreCase)
            && p.Autorizada != decimal.Truncate(p.Autorizada)))
            return "Los artículos medidos en piezas deben autorizarse en cantidades enteras.";
        if (partidas.Any(p => p.Autorizada > p.Solicitada))
            return "La autorización no puede superar la cantidad solicitada.";
        if (partidas.Any(p => p.Autorizada < p.Solicitada && string.IsNullOrWhiteSpace(p.Motivo)))
            return "Cada cantidad reducida requiere un motivo.";
        if (partidas.All(p => p.Autorizada == 0))
            return "Una autorización debe incluir al menos una cantidad mayor que cero.";
        return null;
    }
}
