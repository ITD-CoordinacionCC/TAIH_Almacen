using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record DatosCapturaFisica(Guid Id,Guid UbicacionId,string Tipo,Guid? ArticuloId,Guid? LoteId,
    Guid? EquipoId,decimal? Cantidad,string? Observacion,string? Incidencia,string? Referencia,Guid? ResuelveId);
public sealed record CapturarInventarioFisico(Guid InventarioId,DatosCapturaFisica Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarCapturasFisicas(Guid InventarioId) : IRequest<JsonElement?>;
public interface ICapturasFisicas
{
    Task<Guid> Registrar(CapturarInventarioFisico solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(Guid inventarioId,CancellationToken ct);
}
public sealed class CapturarInventarioFisicoHandler(ICapturasFisicas capturas) : IRequestHandler<CapturarInventarioFisico,Guid>
{
    public Task<Guid> Handle(CapturarInventarioFisico solicitud,CancellationToken ct) => capturas.Registrar(solicitud,ct);
}
public sealed class ConsultarCapturasFisicasHandler(ICapturasFisicas capturas) : IRequestHandler<ConsultarCapturasFisicas,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarCapturasFisicas solicitud,CancellationToken ct) => capturas.Consultar(solicitud.InventarioId,ct);
}
