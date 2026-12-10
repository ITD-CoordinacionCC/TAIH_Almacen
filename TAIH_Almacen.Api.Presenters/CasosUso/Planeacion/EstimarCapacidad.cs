using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record EstimarCapacidad(Guid Tipo, DateOnly Desde, DateOnly Hasta) : IRequest<JsonElement>;
public interface ILecturaCapacidad
{
    Task<JsonElement> Estimar(EstimarCapacidad consulta, CancellationToken cancellationToken);
}
public sealed class EstimarCapacidadHandler(ILecturaCapacidad lectura) : IRequestHandler<EstimarCapacidad,JsonElement>
{
    public Task<JsonElement> Handle(EstimarCapacidad request, CancellationToken cancellationToken)
        => lectura.Estimar(request,cancellationToken);
}
