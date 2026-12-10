using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public enum EstadoExistencia { Libre, Reservado, NoSurtible }

public sealed record ConsultarInventario(string Unidad, string Almacen, string? Clave = null,
    string? Lote = null, string? Ubicacion = null, EstadoExistencia? Estado = null)
    : IRequest<IReadOnlyList<Existencia>>;

public sealed record Existencia(string Clave, string? Lote, string Ubicacion, decimal Fisico,
    decimal Reservado, decimal NoSurtible, decimal Retenido = 0)
{
    public decimal Cuarentena => Retenido;
    public decimal Libre => Fisico - Reservado - NoSurtible;
    public decimal OtrosNoSurtibles => NoSurtible - Retenido;
}

public sealed class UnidadInventarioDistintaException : Exception;

public interface ILecturaInventario
{
    Task<IReadOnlyList<Existencia>> Consultar(ConsultarInventario consulta, CancellationToken cancelacion);
}

public sealed class ConsultarInventarioHandler(ILecturaInventario inventario)
    : IRequestHandler<ConsultarInventario, IReadOnlyList<Existencia>>
{
    public Task<IReadOnlyList<Existencia>> Handle(ConsultarInventario consulta, CancellationToken cancelacion)
        => inventario.Consultar(consulta, cancelacion);
}
