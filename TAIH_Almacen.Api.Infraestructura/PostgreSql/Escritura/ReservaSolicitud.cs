using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class ReservaSolicitud(NpgsqlDataSource principal) : IReservaSolicitud
{
    public async Task<ResultadoReserva> Reservar(ReservarSolicitud solicitud, CancellationToken ct)
    {
        await using var conexion = await principal.OpenConnectionAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);

        NpgsqlCommand Comando(string sql) => new(sql, conexion, transaccion);

        string folio;
        DateTime? fecha;
        await using (var comando = Comando("""
            SELECT folio, estado, requerida_para FROM almacen.requisicion_interna
            WHERE id = @id FOR UPDATE
            """))
        {
            comando.Parameters.AddWithValue("id", solicitud.SolicitudId);
            await using var lector = await comando.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return new(null, null, false, []);
            folio = lector.GetString(0);
            fecha = lector.IsDBNull(2) ? null : lector.GetDateTime(2);
            if (lector.GetString(1) is not ("AUTORIZADA" or "EN_SURTIDO" or "SURTIDA_PARCIAL"))
                return new(folio, fecha, false, []);
        }

        // Adquiere los bloqueos en el mismo orden para todas las solicitudes.
        var existenciasBloqueadas = new List<Guid>();
        await using (var bloqueo = Comando("""
            SELECT e.id
            FROM almacen.existencia e
            JOIN almacen.requisicion_detalle d ON d.articulo_id = e.articulo_id
            WHERE d.requisicion_id = @id AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
            ORDER BY e.id FOR UPDATE OF e
            """))
        {
            bloqueo.Parameters.AddWithValue("id", solicitud.SolicitudId);
            await using var lector = await bloqueo.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                existenciasBloqueadas.Add(lector.GetGuid(0));
        }

        // Lee el saldo en una sentencia posterior al bloqueo para ver reservas ya confirmadas.
        var partidas = new List<PartidaReservada>();
        await using (var asignar = Comando("""
            WITH partidas AS (
                SELECT d.id, d.articulo_id,
                       d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada AS objetivo,
                       COALESCE((SELECT SUM(r.cantidad) FROM almacen.reserva_inventario r
                                 WHERE r.requisicion_detalle_id = d.id AND r.estado = 'ACTIVA'), 0) AS previa
                FROM almacen.requisicion_detalle d
                WHERE d.requisicion_id = @id AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
            ), opciones AS (
                SELECT p.id AS partida_id, e.id AS existencia_id,
                       LEAST(e.disponible, GREATEST(p.objetivo - p.previa - COALESCE(
                           SUM(e.disponible) OVER (PARTITION BY p.id ORDER BY l.caducidad NULLS LAST, e.id
                           ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0), 0)) AS cantidad
                FROM partidas p
                JOIN almacen.v_existencia_disponible e ON e.articulo_id = p.articulo_id
                JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
                LEFT JOIN almacen.lote l ON l.id = e.lote_id
                WHERE e.disponible > 0 AND u.activo AND u.almacen = 'CENTRAL'
                  AND e.id = ANY(@existencias)
                  AND (l.caducidad IS NULL OR l.caducidad > COALESCE((@fecha AT TIME ZONE 'America/Mexico_City')::date, CURRENT_DATE))
            ), nuevas AS (
                INSERT INTO almacen.reserva_inventario
                    (requisicion_detalle_id, existencia_id, cantidad, creado_por)
                SELECT partida_id, existencia_id, cantidad, @operador FROM opciones WHERE cantidad > 0
                RETURNING requisicion_detalle_id, cantidad
            )
            SELECT p.articulo_id, p.previa + COALESCE(SUM(n.cantidad), 0),
                   GREATEST(p.objetivo - p.previa - COALESCE(SUM(n.cantidad), 0), 0)
            FROM partidas p LEFT JOIN nuevas n ON n.requisicion_detalle_id = p.id
            GROUP BY p.id, p.articulo_id, p.previa, p.objetivo
            ORDER BY p.articulo_id
            """))
        {
            asignar.Parameters.AddWithValue("id", solicitud.SolicitudId);
            asignar.Parameters.AddWithValue("existencias", existenciasBloqueadas.ToArray());
            asignar.Parameters.AddWithValue("operador", solicitud.OperadorId);
            asignar.Parameters.AddWithValue("fecha", NpgsqlTypes.NpgsqlDbType.TimestampTz,
                (object?)fecha ?? DBNull.Value);
            await using var lector = await asignar.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                partidas.Add(new(lector.GetGuid(0), lector.GetDecimal(1), lector.GetDecimal(2)));
        }

        await transaccion.CommitAsync(ct);
        return new(folio, fecha, true, partidas);
    }
}