using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraCuarentenas(NpgsqlDataSource principal) : ICuarentenas
{
    public async Task<bool> Registrar(SolicitarCuarentena solicitud, CancellationToken ct)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.solicitar_cuarentena(@op,@saldo,@cantidad,@motivo,@evidencia,@actor)");
        cmd.Parameters.AddWithValue("op",solicitud.OperacionId);
        cmd.Parameters.AddWithValue("saldo",solicitud.ExistenciaId);
        cmd.Parameters.AddWithValue("cantidad",solicitud.Cantidad);
        cmd.Parameters.AddWithValue("motivo",solicitud.Motivo);
        cmd.Parameters.AddWithValue("evidencia",solicitud.Evidencia);
        cmd.Parameters.AddWithValue("actor",solicitud.Responsable);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
