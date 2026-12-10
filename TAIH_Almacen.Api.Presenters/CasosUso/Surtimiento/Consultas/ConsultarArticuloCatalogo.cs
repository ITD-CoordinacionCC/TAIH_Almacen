using MediatR;

namespace TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

public sealed record ArticuloCatalogo(string ClaveArticulo, string Nombre, string Tipo, decimal Existencia, bool Activo);
public sealed record ConsultarArticuloCatalogo(string Clave) : IRequest<ArticuloCatalogo?>;

public interface ILecturaArticuloCatalogo
{
    Task<ArticuloCatalogo?> Consultar(string clave, CancellationToken ct);
}

public sealed class ConsultarArticuloCatalogoHandler(ILecturaArticuloCatalogo lectura)
    : IRequestHandler<ConsultarArticuloCatalogo, ArticuloCatalogo?>
{
    public Task<ArticuloCatalogo?> Handle(ConsultarArticuloCatalogo consulta, CancellationToken ct)
        => lectura.Consultar(consulta.Clave, ct);
}