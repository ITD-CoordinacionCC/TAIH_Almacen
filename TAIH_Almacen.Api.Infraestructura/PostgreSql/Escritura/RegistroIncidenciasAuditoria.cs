using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroIncidenciasAuditoria(NpgsqlDataSource principal) : IRegistroIncidenciasAuditoria
{
    public async Task<long> Reportar(ReportarAdjuntoFaltante reporte, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.reportar_adjunto(@evento,@operacion,@referencia,@actor)");
        cmd.Parameters.AddWithValue("evento",reporte.Evento);
        cmd.Parameters.AddWithValue("operacion",reporte.Operacion);
        cmd.Parameters.AddWithValue("referencia",reporte.Referencia);
        cmd.Parameters.AddWithValue("actor",reporte.Actor);
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
