using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraAlertas(NpgsqlDataSource principal) : IEscrituraAlertas
{
    public async Task<Guid> Publicar(PublicarAlerta alerta, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.abrir_alerta(@tipo,@clave,@ambito,@responsable,@actor,@escalar)");
        cmd.Parameters.AddWithValue("tipo", alerta.Tipo);
        cmd.Parameters.AddWithValue("clave", alerta.ClaveEvento);
        cmd.Parameters.AddWithValue("ambito", alerta.Ambito);
        cmd.Parameters.AddWithValue("responsable", alerta.Responsable);
        cmd.Parameters.AddWithValue("actor", alerta.Actor);
        cmd.Parameters.AddWithValue("escalar", NpgsqlDbType.TimestampTz, (object?)alerta.EscalarEn?.UtcDateTime ?? DBNull.Value);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task Atender(AtenderAlerta alerta, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.atender_alerta(@id,@actor,@resolucion)");
        cmd.Parameters.AddWithValue("id", alerta.Id);
        cmd.Parameters.AddWithValue("actor", alerta.Actor);
        cmd.Parameters.AddWithValue("resolucion", NpgsqlDbType.Text, (object?)alerta.Resolucion ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
