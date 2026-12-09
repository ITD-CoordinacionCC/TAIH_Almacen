using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarEntregaPrevista(string Referencia) : IRequest<EntregaPrevista?>;
public sealed record DetalleEntregaPrevista(Guid ArticuloId, decimal CantidadPrevista);
public sealed record EntregaPrevista(Guid Id, string Referencia, Guid? ProveedorId, DateTimeOffset PrevistaPara, string Estado, IReadOnlyList<DetalleEntregaPrevista> Partidas);
public interface ILecturaEntregasPrevistas
{
    Task<EntregaPrevista?> Consultar(ConsultarEntregaPrevista consulta, CancellationToken cancelacion);
}
public sealed class ConsultarEntregaPrevistaHandler(ILecturaEntregasPrevistas entregas) : IRequestHandler<ConsultarEntregaPrevista, EntregaPrevista?>
{
    public Task<EntregaPrevista?> Handle(ConsultarEntregaPrevista consulta, CancellationToken cancelacion) => entregas.Consultar(consulta, cancelacion);
}
