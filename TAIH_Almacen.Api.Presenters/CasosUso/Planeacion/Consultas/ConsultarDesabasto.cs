using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

public sealed record ConsultarDesabasto(string? Clave, bool ConsiderarEntradas) : IRequest<IReadOnlyList<EvaluacionDesabasto>>;
public sealed record EvaluacionDesabasto(Guid ArticuloId, string Clave, string UnidadMedida, decimal Minimo,
    decimal PuntoReorden, decimal? Maximo, decimal Libre, decimal DemandaSinReserva, decimal Esperada,
    string[] EntregasPendientes, string[] RequisicionesSinCantidadAutorizada, decimal? ConsumoUltimos30Dias,
    decimal? Consumo30DiasAnteriores, DateTimeOffset Corte, bool BajoReorden, decimal? CantidadSugerida,
    bool ConsiderarEntradas)
{
    public decimal CoberturaNeta => Libre - DemandaSinReserva;
    public bool? ConsumoAtipico => Consumo30DiasAnteriores > 0 && ConsumoUltimos30Dias.HasValue
        ? ConsumoUltimos30Dias > 2 * Consumo30DiasAnteriores : null;
}

public interface ILecturaDesabasto
{
    Task<IReadOnlyList<EvaluacionDesabasto>> Consultar(ConsultarDesabasto consulta, CancellationToken cancellationToken);
}

public sealed class ConsultarDesabastoHandler(ILecturaDesabasto lectura)
    : IRequestHandler<ConsultarDesabasto, IReadOnlyList<EvaluacionDesabasto>>
{
    public Task<IReadOnlyList<EvaluacionDesabasto>> Handle(ConsultarDesabasto request, CancellationToken cancellationToken)
        => lectura.Consultar(request, cancellationToken);
}
