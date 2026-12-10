using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

public sealed record ConsultarValidacionRecepcion(Guid RecepcionId) : IRequest<ValidacionRecepcion?>;
public sealed record PartidaValidada(Guid Id, Guid ArticuloId, decimal Recibida, decimal Aceptada,
    decimal? Rechazada, decimal? Retenida, string? Motivo, string? Disposicion,
    bool RequiereAceptacionTecnica, string AceptacionTecnica, string? DictamenObservacion,
    string? DictamenEvidencia, Guid? DictamenPor, DateTimeOffset? DictamenEn);
public sealed record ValidacionRecepcion(Guid Id, string Folio, string Estado, Guid? ValidadaPor,
    DateTimeOffset? ValidadaEn, bool Confirmada, IReadOnlyList<PartidaValidada> Partidas);
public interface ILecturaRecepciones
{
    Task<ValidacionRecepcion?> Consultar(ConsultarValidacionRecepcion consulta, CancellationToken cancelacion);
    Task<ComprobanteRecepcion?> ConsultarComprobante(ConsultarComprobanteRecepcion consulta, CancellationToken cancelacion);
}
public sealed class ConsultarValidacionRecepcionHandler(ILecturaRecepciones recepciones) : IRequestHandler<ConsultarValidacionRecepcion, ValidacionRecepcion?>
{
    public Task<ValidacionRecepcion?> Handle(ConsultarValidacionRecepcion request, CancellationToken cancellationToken)
        => recepciones.Consultar(request, cancellationToken);
}
