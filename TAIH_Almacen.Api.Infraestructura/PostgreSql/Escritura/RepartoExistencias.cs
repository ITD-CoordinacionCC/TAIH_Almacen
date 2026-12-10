using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RepartoExistencias(NpgsqlDataSource principal) : IRepartoExistencias
{
    public async Task<IReadOnlyList<AsignacionReparto>> Repartir(PriorizarReparto reparto, CancellationToken ct)
    {
        await using var conexion = await principal.OpenConnectionAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, conexion, tx);
            cmd.Parameters.AddWithValue("articulo", reparto.ArticuloId);
            cmd.Parameters.AddWithValue("operador", reparto.Operador);
            return cmd;
        }

        var solicitudes = new List<Guid>();
        await using (var bloqueo = Crear("""
            SELECT s.id FROM almacen.requisicion_interna s
            JOIN almacen.requisicion_detalle d ON d.requisicion_id = s.id
            WHERE d.articulo_id = @articulo AND d.cantidad_autorizada > d.cantidad_surtida + d.cantidad_cerrada
              AND s.estado IN ('AUTORIZADA','EN_SURTIDO','SURTIDA_PARCIAL')
            ORDER BY s.id FOR UPDATE OF s
            """))
        await using (var lector = await bloqueo.ExecuteReaderAsync(ct))
            while (await lector.ReadAsync(ct))
                solicitudes.Add(lector.GetGuid(0));

        var resultado = new List<AsignacionReparto>();
        if (solicitudes.Count == 0)
            return resultado;

        var existencias = new List<Guid>();
        await using (var bloqueo = Crear("""
            SELECT id FROM almacen.existencia WHERE articulo_id = @articulo ORDER BY id FOR UPDATE
            """))
        await using (var lector = await bloqueo.ExecuteReaderAsync(ct))
            while (await lector.ReadAsync(ct))
                existencias.Add(lector.GetGuid(0));

        var demandas = new List<(Guid Id, string Folio, string Prioridad, DateTime? Fecha, decimal Pendiente)>();
        await using (var listar = Crear("""
            SELECT d.id, s.folio, s.prioridad, s.requerida_para,
                   d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada - COALESCE(r.total, 0)
            FROM almacen.requisicion_detalle d
            JOIN almacen.requisicion_interna s ON s.id = d.requisicion_id
            LEFT JOIN LATERAL (
                SELECT SUM(cantidad) AS total FROM almacen.reserva_inventario
                WHERE requisicion_detalle_id = d.id AND estado = 'ACTIVA'
            ) r ON true
            WHERE d.articulo_id = @articulo AND s.id = ANY(@solicitudes)
              AND d.cantidad_autorizada - d.cantidad_surtida - d.cantidad_cerrada > COALESCE(r.total, 0)
            ORDER BY (s.prioridad = 'URGENTE') DESC, s.solicitado_en, s.id
            """))
        {
            listar.Parameters.AddWithValue("solicitudes", solicitudes.ToArray());
            await using var lector = await listar.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                demandas.Add((lector.GetGuid(0), lector.GetString(1), lector.GetString(2),
                    lector.IsDBNull(3) ? null : lector.GetDateTime(3), lector.GetDecimal(4)));
        }

        foreach (var demanda in demandas)
        {
            await using var asignar = Crear("""
                WITH opciones AS (
                    SELECT e.id, LEAST(e.disponible, GREATEST(@pendiente - COALESCE(
                        SUM(e.disponible) OVER (ORDER BY l.caducidad NULLS LAST, e.id
                        ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0), 0)) AS cantidad
                    FROM almacen.v_existencia_disponible e
                    JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
                    LEFT JOIN almacen.lote l ON l.id = e.lote_id
                    WHERE e.id = ANY(@existencias) AND e.disponible > 0
                      AND u.activo AND u.almacen = 'CENTRAL'
                      AND (l.caducidad IS NULL OR l.caducidad >
                           COALESCE((@fecha AT TIME ZONE 'America/Mexico_City')::date, CURRENT_DATE))
                ), nuevas AS (
                    INSERT INTO almacen.reserva_inventario
                        (requisicion_detalle_id, existencia_id, cantidad, creado_por)
                    SELECT @partida, id, cantidad, @operador FROM opciones WHERE cantidad > 0
                    RETURNING cantidad
                )
                SELECT COALESCE(SUM(cantidad), 0) FROM nuevas
                """);
            asignar.Parameters.AddWithValue("existencias", existencias.ToArray());
            asignar.Parameters.AddWithValue("fecha", NpgsqlDbType.TimestampTz, (object?)demanda.Fecha ?? DBNull.Value);
            asignar.Parameters.AddWithValue("partida", demanda.Id);
            asignar.Parameters.AddWithValue("pendiente", demanda.Pendiente);
            var cantidad = (decimal)(await asignar.ExecuteScalarAsync(ct))!;
            resultado.Add(new(demanda.Folio, demanda.Prioridad, demanda.Pendiente, cantidad, demanda.Pendiente - cantidad));
        }

        await using var auditoria = Crear("""
            SELECT almacen.registrar_bitacora_operativa(@operador, 'REPARTO_PRIORIZADO', 'articulo', @articulo, @detalle)
            """);
        auditoria.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new { reparto.Justificacion, Criterio = "URGENTE_Y_ANTIGUEDAD", Asignaciones = resultado }));
        await auditoria.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return resultado;
    }
}