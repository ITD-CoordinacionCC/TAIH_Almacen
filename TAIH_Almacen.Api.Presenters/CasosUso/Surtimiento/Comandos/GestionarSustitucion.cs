using MediatR;
using System.Text.Json;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

public sealed record ProponerSustitucion(Guid PartidaId, Guid EquivalenciaId, int Presentaciones, Guid Operador)
    : IRequest<Guid>;
public sealed record DecidirSustitucion(Guid PropuestaId, string Etapa, bool Aceptada, string Evidencia,
    string? Motivo, Guid Operador) : IRequest<string?>;

public sealed record SurtirSustitucion(Guid PropuestaId, Guid OperacionId, Guid ExistenciaId, Guid Operador)
    : IRequest<JsonElement?>;

public interface ISustituciones
{
    Task<JsonElement?> Surtir(SurtirSustitucion comando, CancellationToken ct);
    Task<Guid> Proponer(ProponerSustitucion comando, CancellationToken ct);
    Task<string?> Decidir(DecidirSustitucion comando, CancellationToken ct);
}

public sealed class GestionarSustitucionHandler(ISustituciones sustituciones)
    : IRequestHandler<ProponerSustitucion, Guid>, IRequestHandler<DecidirSustitucion, string?>, IRequestHandler<SurtirSustitucion, JsonElement?>
{
    public Task<JsonElement?> Handle(SurtirSustitucion comando, CancellationToken ct)
        => sustituciones.Surtir(comando, ct);

    public Task<Guid> Handle(ProponerSustitucion comando, CancellationToken ct) => sustituciones.Proponer(comando, ct);
    public Task<string?> Handle(DecidirSustitucion comando, CancellationToken ct) => sustituciones.Decidir(comando, ct);
}