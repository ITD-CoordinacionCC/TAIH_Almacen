using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record ConfigurarUbicacion(Guid Id, string Zona, string Condicion, decimal? CapacidadMaxima,
    string? UnidadCapacidad, string Motivo, Guid Usuario) : IRequest<bool>;
public interface IConfiguracionUbicacion
{
    Task<bool> Configurar(ConfigurarUbicacion solicitud, CancellationToken ct);
}
public sealed class ConfigurarUbicacionHandler(IConfiguracionUbicacion ubicaciones) : IRequestHandler<ConfigurarUbicacion,bool>
{
    public Task<bool> Handle(ConfigurarUbicacion request, CancellationToken ct) => ubicaciones.Configurar(request,ct);
}
