using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

public sealed record ConsultarSeguimientoReabasto(string Folio) : IRequest<SeguimientoReabasto?>;
public sealed record SeguimientoReabasto(string Folio, Guid PropuestaId, string Canal, DateTimeOffset LimiteRespuesta,
    JsonElement Respaldo, decimal Solicitada, decimal Confirmada, decimal Recibida, decimal Pendiente,
    string Estado, JsonElement Entradas, Guid GeneradaPor, DateTimeOffset GeneradaEn, JsonElement Historial);

public sealed record ConsultarMateriales(string Folio) : IRequest<JsonElement?>;
public sealed class ConsultarMaterialesHandler(ILecturaSeguimientoReabasto lectura) : IRequestHandler<ConsultarMateriales,JsonElement?>
{
    public Task<JsonElement?> Handle(ConsultarMateriales request, CancellationToken cancellationToken)
        => lectura.Materiales(request.Folio, cancellationToken);
}

public interface ILecturaSeguimientoReabasto
{
    Task<JsonElement?> Materiales(string folio, CancellationToken cancellationToken);
    Task<SeguimientoReabasto?> Consultar(string folio, CancellationToken cancellationToken);
}

public sealed class ConsultarSeguimientoReabastoHandler(ILecturaSeguimientoReabasto lectura)
    : IRequestHandler<ConsultarSeguimientoReabasto, SeguimientoReabasto?>
{
    public Task<SeguimientoReabasto?> Handle(ConsultarSeguimientoReabasto request, CancellationToken cancellationToken)
        => lectura.Consultar(request.Folio, cancellationToken);
}
