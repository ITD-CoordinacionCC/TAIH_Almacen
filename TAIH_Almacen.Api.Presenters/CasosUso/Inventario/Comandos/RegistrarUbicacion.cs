using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record RegistrarUbicacion(string Almacen, Guid? AreaId, string Clave, string? Descripcion, string Condicion,
    string Zona = "SIN-ASIGNAR", decimal? CapacidadMaxima = null, string? UnidadCapacidad = null) : IRequest<Guid?>;

public interface IEscrituraUbicaciones
{
    Task<Guid?> Registrar(RegistrarUbicacion comando, CancellationToken cancelacion);
}

public sealed class RegistrarUbicacionHandler(IEscrituraUbicaciones ubicaciones) : IRequestHandler<RegistrarUbicacion, Guid?>
{
    public Task<Guid?> Handle(RegistrarUbicacion comando, CancellationToken cancelacion) => ubicaciones.Registrar(comando, cancelacion);
}
