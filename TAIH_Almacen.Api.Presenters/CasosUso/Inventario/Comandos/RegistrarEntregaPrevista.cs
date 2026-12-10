using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record PartidaPrevista(Guid ArticuloId, decimal Cantidad);
public sealed record RegistrarEntregaPrevista(string Referencia, Guid? ProveedorId, DateTimeOffset PrevistaPara, IReadOnlyList<PartidaPrevista> Partidas) : IRequest<ResultadoEntregaPrevista>;
public sealed record ResultadoEntregaPrevista(Guid Id, bool Creada, bool Conflicto, Guid? ExcepcionId = null, string? Motivo = null);
public interface IEscrituraEntregasPrevistas
{
    Task<ResultadoEntregaPrevista> Registrar(RegistrarEntregaPrevista comando, CancellationToken cancelacion);
}
public sealed class RegistrarEntregaPrevistaHandler(IEscrituraEntregasPrevistas entregas) : IRequestHandler<RegistrarEntregaPrevista, ResultadoEntregaPrevista>
{
    public Task<ResultadoEntregaPrevista> Handle(RegistrarEntregaPrevista comando, CancellationToken cancelacion) => entregas.Registrar(comando, cancelacion);
}
