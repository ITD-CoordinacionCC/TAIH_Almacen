using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record PartidaCierreFisico(Guid CapturaId,Guid? DetalleId,Guid? EquipoId,Guid? InvestigacionId,
    decimal SaldoEsperado,decimal CantidadAprobada,string Justificacion,string Evidencia);
public sealed record AutorizacionCierreFisico(Guid OperacionId,string Evidencia,string Destinatario,IReadOnlyList<PartidaCierreFisico> Partidas);
public sealed record CerrarInventarioFisico(Guid InventarioId,AutorizacionCierreFisico Datos,Guid UsuarioId) : IRequest<Guid>;
public sealed record ConsultarActaInventario(Guid InventarioId) : IRequest<JsonElement?>;
public interface ICierresInventario
{
    Task<Guid> Cerrar(CerrarInventarioFisico solicitud,CancellationToken ct);
    Task<JsonElement?> Consultar(Guid inventarioId,CancellationToken ct);
}
public sealed class CerrarInventarioFisicoHandler(ICierresInventario cierres) : IRequestHandler<CerrarInventarioFisico,Guid>
{
    public Task<Guid> Handle(CerrarInventarioFisico solicitud,CancellationToken ct) => cierres.Cerrar(solicitud,ct);
}
public sealed class ConsultarActaInventarioHandler(ICierresInventario cierres) : IRequestHandler<ConsultarActaInventario,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarActaInventario solicitud,CancellationToken ct) => cierres.Consultar(solicitud.InventarioId,ct);
}
