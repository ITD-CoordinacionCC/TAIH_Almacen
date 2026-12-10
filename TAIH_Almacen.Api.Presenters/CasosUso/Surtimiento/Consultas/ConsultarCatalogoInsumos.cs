using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

public sealed record InsumoCatalogo(string Clave, string Nombre, string UnidadBase);
public sealed record ConsultarCatalogoInsumos(string Busqueda) : IRequest<IReadOnlyList<InsumoCatalogo>>;

public interface ICatalogoInsumos
{
    Task<IReadOnlyList<InsumoCatalogo>> Buscar(string busqueda, CancellationToken ct);
}

public sealed class ConsultarCatalogoInsumosHandler(ICatalogoInsumos catalogo)
    : IRequestHandler<ConsultarCatalogoInsumos, IReadOnlyList<InsumoCatalogo>>
{
    public Task<IReadOnlyList<InsumoCatalogo>> Handle(ConsultarCatalogoInsumos consulta, CancellationToken ct)
        => catalogo.Buscar(consulta.Busqueda, ct);
}