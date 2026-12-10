using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraReubicaciones(NpgsqlDataSource principal) : IReubicaciones
{
    public async Task<Guid> Registrar(ReubicarExistencia solicitud, CancellationToken cancelacion)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.reubicar(@op,@origen,@destino,@cantidad,@usuario)");
        cmd.Parameters.AddWithValue("op", solicitud.OperacionId);
        cmd.Parameters.AddWithValue("origen", solicitud.ExistenciaOrigenId);
        cmd.Parameters.AddWithValue("destino", solicitud.UbicacionDestinoId);
        cmd.Parameters.AddWithValue("cantidad", solicitud.Cantidad);
        cmd.Parameters.AddWithValue("usuario", solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(cancelacion))!;
    }
}
