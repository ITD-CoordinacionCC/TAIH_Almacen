using MediatR;
namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

public sealed record SolicitarCuarentena(Guid OperacionId, Guid ExistenciaId, decimal Cantidad,
    string Motivo, string Evidencia, Guid Responsable) : IRequest<bool>;

public interface ICuarentenas
{
    Task<bool> Registrar(SolicitarCuarentena solicitud, CancellationToken ct);
}

public sealed class SolicitarCuarentenaHandler(ICuarentenas escritura) : IRequestHandler<SolicitarCuarentena,bool>
{
    public Task<bool> Handle(SolicitarCuarentena solicitud, CancellationToken ct) => escritura.Registrar(solicitud,ct);
}
