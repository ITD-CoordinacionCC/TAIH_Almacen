using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaFaltantesSolicitud(NpgsqlDataSource replica) : ILecturaFaltantesSolicitud
{
    public async Task<FaltantesSolicitud?> Consultar(Guid solicitudId, CancellationToken ct)
    {
        await using var comando = replica.CreateCommand("""
            SELECT s.folio, s.estado, d.articulo_id, d.cantidad_autorizada, d.cantidad_surtida,
                   d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada, d.id
            FROM almacen.requisicion_interna s
            LEFT JOIN almacen.requisicion_detalle d
              ON d.requisicion_id = s.id
             AND s.estado IN ('AUTORIZADA', 'EN_SURTIDO', 'SURTIDA_PARCIAL')
             AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
            WHERE s.id = @id
            ORDER BY d.articulo_id
            """);
        comando.Parameters.AddWithValue("id", solicitudId);
        await using var lector = await comando.ExecuteReaderAsync(ct);
        if (!await lector.ReadAsync(ct))
            return null;

        var folio = lector.GetString(0);
        var estado = lector.GetString(1);
        var partidas = new List<FaltanteSolicitud>();
        do
        {
            if (!lector.IsDBNull(2))
                partidas.Add(new(lector.GetGuid(2), lector.GetDecimal(3), lector.GetDecimal(4), lector.GetDecimal(5), lector.GetGuid(6)));
        } while (await lector.ReadAsync(ct));
        return new(folio, estado, partidas);
    }
}