using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class CambioReservaSolicitud(NpgsqlDataSource principal) : ICambioReservaSolicitud
{
    public async Task<ResultadoCambioReserva?> Aplicar(CambiarReservaSolicitud cambio, CancellationToken ct)
    {
        await using var conexion = await principal.OpenConnectionAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);

        Guid id;
        string estado;
        await using (var buscar = new NpgsqlCommand("""
            SELECT id, estado FROM almacen.requisicion_interna WHERE folio = @folio FOR UPDATE
            """, conexion, tx))
        {
            buscar.Parameters.AddWithValue("folio", cambio.Folio);
            await using var lector = await buscar.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            id = lector.GetGuid(0);
            estado = lector.GetString(1);
        }

        if (estado is not ("AUTORIZADA" or "EN_SURTIDO" or "SURTIDA_PARCIAL") &&
            !(cambio.Cancelar && estado == "CANCELADA"))
            return new(cambio.Folio, estado, false, 0, []);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, conexion, tx);
            cmd.Parameters.AddWithValue("id", id);
            return cmd;
        }

        decimal liberada = 0;
        if (estado != "CANCELADA")
        {
            await using (var bloqueo = Crear("""
                SELECT e.id FROM almacen.existencia e
                WHERE EXISTS (
                    SELECT 1 FROM almacen.reserva_inventario r
                    JOIN almacen.requisicion_detalle d ON d.id = r.requisicion_detalle_id
                    WHERE d.requisicion_id = @id AND r.existencia_id = e.id AND r.estado = 'ACTIVA'
                )
                ORDER BY e.id FOR UPDATE OF e
                """))
                await bloqueo.ExecuteNonQueryAsync(ct);

            await using (var liberar = Crear("""
                WITH liberadas AS (
                    UPDATE almacen.reserva_inventario r SET estado = 'LIBERADA'
                    FROM almacen.requisicion_detalle d, almacen.v_existencia_disponible e
                    JOIN almacen.articulo a ON a.id = e.articulo_id
                    JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
                    LEFT JOIN almacen.lote l ON l.id = e.lote_id
                    WHERE r.requisicion_detalle_id = d.id AND d.requisicion_id = @id
                      AND e.id = r.existencia_id AND r.estado = 'ACTIVA'
                      AND (@cancelar OR NOT a.activo OR NOT u.activo OR e.cuarentena > 0
                        OR e.cantidad < e.reservada
                        OR r.vence_en <= GREATEST(now(), @fecha)
                        OR (a.controla_caducidad AND (l.caducidad IS NULL
                            OR l.caducidad <= (@fecha AT TIME ZONE 'America/Mexico_City')::date)))
                    RETURNING r.cantidad
                )
                SELECT COALESCE(SUM(cantidad), 0) FROM liberadas
                """))
            {
                liberar.Parameters.AddWithValue("cancelar", cambio.Cancelar);
                AgregarFecha(liberar, cambio.NuevaFecha);
                liberada = (decimal)(await liberar.ExecuteScalarAsync(ct))!;
            }

            await using (var actualizar = Crear("""
                UPDATE almacen.requisicion_interna
                SET estado = CASE WHEN @cancelar THEN 'CANCELADA' ELSE estado END,
                    requerida_para = CASE WHEN @cancelar THEN requerida_para ELSE @fecha END
                WHERE id = @id RETURNING estado
                """))
            {
                actualizar.Parameters.AddWithValue("cancelar", cambio.Cancelar);
                AgregarFecha(actualizar, cambio.NuevaFecha);
                estado = (string)(await actualizar.ExecuteScalarAsync(ct))!;
            }

            await using var registro = Crear("""
                INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
                VALUES (@operador, @accion, 'requisicion_interna', @id, @detalle)
                """);
            registro.Parameters.AddWithValue("operador", cambio.Operador);
            registro.Parameters.AddWithValue("accion", cambio.Cancelar ? "RESERVA_CANCELADA" : "RESERVA_REPROGRAMADA");
            registro.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
                JsonSerializer.Serialize(new { cambio.Folio, cambio.Motivo, cambio.NuevaFecha, Liberada = liberada }));
            await registro.ExecuteNonQueryAsync(ct);
        }

        var partidas = new List<SaldoCambioReserva>();
        await using (var saldo = Crear("""
            SELECT d.articulo_id, d.cantidad_surtida, COALESCE(r.total, 0),
                   CASE WHEN @cancelada THEN 0 ELSE GREATEST(
                     COALESCE(d.cantidad_autorizada, 0) - d.cantidad_surtida - COALESCE(r.total, 0), 0) END
            FROM almacen.requisicion_detalle d
            LEFT JOIN LATERAL (
                SELECT SUM(cantidad) AS total FROM almacen.reserva_inventario
                WHERE requisicion_detalle_id = d.id AND estado = 'ACTIVA'
            ) r ON true
            WHERE d.requisicion_id = @id ORDER BY d.articulo_id
            """))
        {
            saldo.Parameters.AddWithValue("cancelada", estado == "CANCELADA");
            await using var lector = await saldo.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                partidas.Add(new(lector.GetGuid(0), lector.GetDecimal(1), lector.GetDecimal(2), lector.GetDecimal(3)));
        }

        await tx.CommitAsync(ct);
        return new(cambio.Folio, estado, true, liberada, partidas);
    }

    private static void AgregarFecha(NpgsqlCommand cmd, DateTimeOffset? fecha)
        => cmd.Parameters.AddWithValue("fecha", NpgsqlDbType.TimestampTz, (object?)fecha?.UtcDateTime ?? DBNull.Value);
}