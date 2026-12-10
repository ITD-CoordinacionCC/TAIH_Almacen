using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class InspeccionesResguardo(NpgsqlDataSource principal, NpgsqlDataSource replica) : IInspecciones
{
    public async Task<Guid> Registrar(RegistrarInspeccion solicitud, CancellationToken ct)
    {
        var d = solicitud.Datos;
        await using var cmd = principal.CreateCommand("SELECT almacen.inspeccionar_resguardo(@zona,@actor,@t,@h,@l,@s,@e,@nota,@prueba)");
        cmd.Parameters.AddWithValue("zona",d.UbicacionId);
        cmd.Parameters.AddWithValue("actor",solicitud.Responsable);
        cmd.Parameters.AddWithValue("t",NpgsqlDbType.Numeric,(object?)d.Temperatura ?? DBNull.Value);
        cmd.Parameters.AddWithValue("h",NpgsqlDbType.Numeric,(object?)d.Humedad ?? DBNull.Value);
        cmd.Parameters.AddWithValue("l",NpgsqlDbType.Boolean,(object?)d.LimpiezaConforme ?? DBNull.Value);
        cmd.Parameters.AddWithValue("s",NpgsqlDbType.Boolean,(object?)d.SeguridadConforme ?? DBNull.Value);
        cmd.Parameters.AddWithValue("e",d.EquipoDisponible!.Value);
        cmd.Parameters.AddWithValue("nota",NpgsqlDbType.Text,(object?)d.Observacion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("prueba",NpgsqlDbType.Text,(object?)d.Evidencia ?? DBNull.Value);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(ConsultarInspeccion solicitud, CancellationToken ct)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT jsonb_build_object('inspeccion',to_jsonb(c),'incidencia',to_jsonb(i))::text
            FROM almacen.condicion_resguardo c JOIN almacen.ubicacion u ON u.id=c.ubicacion_id
            LEFT JOIN almacen.incidencia_resguardo i ON i.inspeccion_id=c.id
            WHERE c.id=@id AND u.almacen='CENTRAL'
            """);
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
