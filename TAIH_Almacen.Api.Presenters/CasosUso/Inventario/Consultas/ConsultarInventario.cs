using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public enum EstadoExistencia { Libre, Reservado, NoSurtible }

public sealed record ConsultarInventario(string Almacen, string? Clave = null,
    string? Lote = null, string? Ubicacion = null, EstadoExistencia? Estado = null)
    : IRequest<IReadOnlyList<Existencia>>;

public sealed record Existencia(string Clave, string? Lote, string Ubicacion, decimal Fisico,
    decimal Reservado, decimal NoSurtible)
{
    public decimal Cuarentena { get; init; }
    public decimal Libre => Fisico - Reservado - NoSurtible;
}

public interface ILecturaInventario
{
    Task<IReadOnlyList<Existencia>> Consultar(ConsultarInventario consulta, CancellationToken cancelacion);
}

public sealed class ConsultarInventarioHandler(ILecturaInventario inventario)
    : IRequestHandler<ConsultarInventario, IReadOnlyList<Existencia>>
{
    public Task<IReadOnlyList<Existencia>> Handle(ConsultarInventario request, CancellationToken cancellationToken)
        => inventario.Consultar(request, cancellationToken);
}
