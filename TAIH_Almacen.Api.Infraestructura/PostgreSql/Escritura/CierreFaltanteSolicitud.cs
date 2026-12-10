using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class CierreFaltanteSolicitud(NpgsqlDataSource principal) : ICierreFaltanteSolicitud
{
    public async Task<JsonElement?> Cerrar(CerrarFaltanteSolicitud solicitud, CancellationToken ct)
    {
        await using var sql = principal.CreateCommand(
            "SELECT almacen.cerrar_faltante_solicitud(@solicitud,@partida,@operador,@motivo)::text");
        sql.Parameters.AddWithValue("solicitud", solicitud.SolicitudId);
        sql.Parameters.AddWithValue("partida", solicitud.PartidaId);
        sql.Parameters.AddWithValue("operador", solicitud.OperadorId);
        sql.Parameters.AddWithValue("motivo", solicitud.Motivo);
        return await sql.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}