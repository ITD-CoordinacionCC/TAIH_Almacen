namespace TAIH_Almacen.Api.Domain.Politicas;

public enum EstadoSustitucionInsumo
{
    NoProcede,
    PendienteDeConformidad,
    PendienteDeValidacion,
    Rechazada,
    Autorizada
}

public sealed record CondicionesSustitucionInsumo(
    Guid ArticuloOriginal,
    Guid ArticuloSustituto,
    string PresentacionSustituta,
    decimal CantidadSustituta,
    decimal FaltanteOriginal,
    bool TieneEquivalenciaAprobada,
    bool? ConformidadDelArea,
    bool RequiereValidacion,
    bool? DictamenDelValidador);

public static class PoliticaSustitucionInsumo
{
    public static EstadoSustitucionInsumo Evaluar(CondicionesSustitucionInsumo condiciones)
    {
        if (condiciones.ArticuloOriginal == Guid.Empty ||
            condiciones.ArticuloSustituto == Guid.Empty ||
            condiciones.ArticuloOriginal == condiciones.ArticuloSustituto ||
            string.IsNullOrWhiteSpace(condiciones.PresentacionSustituta) ||
            condiciones.CantidadSustituta <= 0 ||
            condiciones.FaltanteOriginal <= 0 ||
            !condiciones.TieneEquivalenciaAprobada)
            return EstadoSustitucionInsumo.NoProcede;

        if (condiciones.ConformidadDelArea == false ||
            (condiciones.RequiereValidacion && condiciones.DictamenDelValidador == false))
            return EstadoSustitucionInsumo.Rechazada;

        if (condiciones.ConformidadDelArea is null)
            return EstadoSustitucionInsumo.PendienteDeConformidad;

        if (condiciones.RequiereValidacion && condiciones.DictamenDelValidador is null)
            return EstadoSustitucionInsumo.PendienteDeValidacion;

        return EstadoSustitucionInsumo.Autorizada;
    }
}