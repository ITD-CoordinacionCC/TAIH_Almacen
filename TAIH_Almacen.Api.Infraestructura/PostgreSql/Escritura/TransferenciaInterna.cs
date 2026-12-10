using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class TransferenciaInterna(NpgsqlDataSource principal) : ITransferenciaInterna
{
    public async Task<ResultadoTransferencia> Preparar(PrepararTransferencia solicitud, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);
        var folio = $"TR-{solicitud.OperacionId:N}";

        await using (var alta = new NpgsqlCommand("""
            INSERT INTO almacen.transferencia (id, folio, origen, destino, estado, registrado_por)
            SELECT @id, @folio, o.almacen, d.almacen, 'PREPARADA', @operador
            FROM almacen.ubicacion o CROSS JOIN almacen.ubicacion d
            WHERE o.id = @origen AND d.id = @destino
              AND o.activo AND d.activo AND o.almacen <> d.almacen
            ON CONFLICT DO NOTHING
            """, cn, tx))
        {
            alta.Parameters.AddWithValue("id", solicitud.OperacionId);
            alta.Parameters.AddWithValue("folio", folio);
            alta.Parameters.AddWithValue("operador", solicitud.Operador);
            alta.Parameters.AddWithValue("origen", solicitud.OrigenId);
            alta.Parameters.AddWithValue("destino", solicitud.DestinoId);
            if (await alta.ExecuteNonQueryAsync(ct) != 1)
                throw new TransferenciaInvalidaException("El origen o destino no esta habilitado, o la operacion ya existe.");
        }

        var partidas = solicitud.Partidas.OrderBy(p => p.ExistenciaId).ToArray();
        foreach (var partida in partidas)
        {
            await using var linea = new NpgsqlCommand("""
                INSERT INTO almacen.transferencia_detalle
                    (transferencia_id, articulo_id, lote_id, cantidad_enviada)
                SELECT @id, e.articulo_id, e.lote_id, @cantidad
                FROM almacen.existencia e JOIN almacen.articulo a ON a.id = e.articulo_id
                WHERE e.id = @existencia AND e.ubicacion_id = @origen AND a.tipo <> 'EQUIPO'
                """, cn, tx);
            linea.Parameters.AddWithValue("id", solicitud.OperacionId);
            linea.Parameters.AddWithValue("origen", solicitud.OrigenId);
            linea.Parameters.AddWithValue("existencia", partida.ExistenciaId);
            linea.Parameters.AddWithValue("cantidad", partida.Cantidad);
            if (await linea.ExecuteNonQueryAsync(ct) != 1)
                throw new TransferenciaInvalidaException("Una partida no corresponde a la ubicacion de origen.");
        }

        await using var log = new NpgsqlCommand("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, 'TRANSFERENCIA_AUTORIZADA', 'transferencia', @id, @detalle)
            """, cn, tx);
        log.Parameters.AddWithValue("operador", solicitud.Operador);
        log.Parameters.AddWithValue("id", solicitud.OperacionId);
        log.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(
            new Autorizacion(solicitud.VigenteHasta, solicitud.OrigenId, solicitud.DestinoId, partidas)));
        await log.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return new(solicitud.OperacionId, folio, "PREPARADA");
    }

    public async Task<ResultadoTransferencia?> Despachar(DespacharTransferencia solicitud, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("id", solicitud.TransferenciaId);
            cmd.Parameters.AddWithValue("operador", solicitud.Operador);
            return cmd;
        }

        string folio;
        string destino;
        Autorizacion autorizacion;
        await using (var buscar = Crear("""
            SELECT t.folio, t.estado, t.destino, b.detalle::text
            FROM almacen.transferencia t
            LEFT JOIN almacen.bitacora b ON b.entidad_id = t.id AND b.entidad = 'transferencia'
                AND b.accion = 'TRANSFERENCIA_AUTORIZADA'
            WHERE t.id = @id FOR UPDATE OF t
            """))
        {
            await using var lector = await buscar.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            folio = lector.GetString(0);
            destino = lector.GetString(2);
            var estado = lector.GetString(1);
            if (estado is "DESPACHADA" or "RECIBIDA" or "CONCILIADA")
                return new(solicitud.TransferenciaId, folio, estado);
            if (estado != "PREPARADA" || lector.IsDBNull(3))
                throw new TransferenciaInvalidaException("La transferencia no tiene una autorizacion de despacho.");
            autorizacion = JsonSerializer.Deserialize<Autorizacion>(lector.GetString(3))
                ?? throw new TransferenciaInvalidaException("No se encontro la autorizacion.");
            if (autorizacion.VigenteHasta <= DateTimeOffset.UtcNow)
                throw new TransferenciaInvalidaException("La autorizacion de transferencia vencio.");
        }

        await using (var ubicaciones = Crear("""
            SELECT id FROM almacen.ubicacion
            WHERE id IN (@origen, @destino) AND activo ORDER BY id FOR SHARE
            """))
        {
            ubicaciones.Parameters.AddWithValue("origen", autorizacion.OrigenId);
            ubicaciones.Parameters.AddWithValue("destino", autorizacion.DestinoId);
            await using var lector = await ubicaciones.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct) || !await lector.ReadAsync(ct))
                throw new TransferenciaInvalidaException("El origen o destino se deshabilito.");
        }

        foreach (var partida in autorizacion.Partidas)
        {
            await using var bloquear = Crear("""
                SELECT id FROM almacen.existencia WHERE id = @existencia FOR UPDATE
                """);
            bloquear.Parameters.AddWithValue("existencia", partida.ExistenciaId);
            if (await bloquear.ExecuteScalarAsync(ct) is null)
                throw new TransferenciaInvalidaException("Una existencia de origen ya no esta disponible.");
        }

        foreach (var partida in autorizacion.Partidas)
        {
            await using var descontar = Crear("""
                WITH saldo AS (
                    UPDATE almacen.existencia x
                    SET cantidad = x.cantidad - @cantidad, version = x.version + 1, actualizado_en = now()
                    FROM almacen.v_existencia_disponible e
                    JOIN almacen.articulo a ON a.id = e.articulo_id
                    WHERE x.id = e.id AND x.id = @existencia AND x.ubicacion_id = @origen
                      AND a.tipo <> 'EQUIPO' AND (NOT a.controla_lote OR e.lote_id IS NOT NULL)
                      AND e.disponible >= @cantidad
                    RETURNING x.articulo_id, x.lote_id, x.ubicacion_id, x.cantidad
                )
                INSERT INTO almacen.movimiento
                  (tipo, articulo_id, lote_id, ubicacion_id, cantidad, saldo_resultante,
                   referencia_tipo, referencia_id, usuario_id)
                SELECT 'TRASPASO_SALIDA', articulo_id, lote_id, ubicacion_id, @cantidad,
                       cantidad, 'TRANSFERENCIA', @id, @operador FROM saldo
                """);
            descontar.Parameters.AddWithValue("origen", autorizacion.OrigenId);
            descontar.Parameters.AddWithValue("existencia", partida.ExistenciaId);
            descontar.Parameters.AddWithValue("cantidad", partida.Cantidad);
            if (await descontar.ExecuteNonQueryAsync(ct) != 1)
                throw new TransferenciaInvalidaException("El saldo elegible no alcanza para una partida.");
        }

        await using var finalizar = Crear("""
            UPDATE almacen.transferencia SET estado = 'DESPACHADA' WHERE id = @id;
            INSERT INTO almacen.outbox_evento (agregado_tipo, agregado_id, tipo_evento, payload, correlation_id)
            VALUES ('transferencia', @id, 'almacen.transferencia.despachada', @payload, @id);
            """);
        finalizar.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(
            new { solicitud.TransferenciaId, Folio = folio, Destino = destino, autorizacion.DestinoId, solicitud.Operador }));
        await finalizar.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return new(solicitud.TransferenciaId, folio, "DESPACHADA");
    }

    private sealed record Autorizacion(DateTimeOffset VigenteHasta, Guid OrigenId, Guid DestinoId,
        PartidaTransferencia[] Partidas);
}