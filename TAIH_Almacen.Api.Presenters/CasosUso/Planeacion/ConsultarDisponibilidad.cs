using System.Text.Json;
using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

public sealed record ConsultarDisponibilidad(Guid Servicio, Guid Tipo, DateOnly Desde, DateOnly Hasta)
    : IRequest<DisponibilidadServicio?>;

public sealed record CoberturaInsumo(string Clave, decimal? Atenciones);

public sealed record DisponibilidadServicio(Guid ServicioId, Guid TipoAtencionId, DateOnly Desde, DateOnly Hasta,
    DateTimeOffset FechaActualizacion, decimal? Capacidad, string? Motivo, string[] Limitantes, CoberturaInsumo[] Insumos);

public sealed class ConsultarDisponibilidadHandler(ILecturaCapacidad lectura)
    : IRequestHandler<ConsultarDisponibilidad, DisponibilidadServicio?>
{
    public async Task<DisponibilidadServicio?> Handle(ConsultarDisponibilidad request, CancellationToken cancellationToken)
    {
        var corte = await lectura.Estimar(new EstimarCapacidad(request.Tipo, request.Desde, request.Hasta), cancellationToken);
        if (corte.GetProperty("servicioId").GetGuid() != request.Servicio)
            return null;

        var capacidad = corte.GetProperty("capacidad");
        var insumos = corte.TryGetProperty("insumos", out var detalle) && detalle.ValueKind == JsonValueKind.Array
            ? detalle.EnumerateArray().Select(i => new CoberturaInsumo(i.GetProperty("clave").GetString()!,
                i.GetProperty("incompleto").GetBoolean() ? null : i.GetProperty("atenciones").GetDecimal())).ToArray()
            : Array.Empty<CoberturaInsumo>();
        var limitantes = corte.TryGetProperty("limitantes", out var claves) && claves.ValueKind == JsonValueKind.Array
            ? claves.Deserialize<string[]>()! : Array.Empty<string>();
        return new(request.Servicio, request.Tipo, request.Desde, request.Hasta,
            corte.GetProperty("corte").GetDateTimeOffset(), capacidad.ValueKind == JsonValueKind.Null ? null : capacidad.GetDecimal(),
            corte.GetProperty("motivo").GetString(), limitantes, insumos);
    }
}
