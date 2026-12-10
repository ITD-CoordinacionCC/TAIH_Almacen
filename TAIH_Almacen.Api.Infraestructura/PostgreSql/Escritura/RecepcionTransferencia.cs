using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RecepcionTransferencia(NpgsqlDataSource principal) : IRecepcionTransferencia
{
    public async Task<ResultadoRecepcionTransferencia?> Recibir(RecibirTransferencia recepcion, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);
        var recibidas = recepcion.Partidas.OrderBy(p => p.ArticuloId).ThenBy(p => p.LoteId).ToArray();

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("id", recepcion.TransferenciaId);
            cmd.Parameters.AddWithValue("operador", recepcion.Operador);
            return cmd;
        }

        string folio;
        string estado;
        string destino;
        await using (var consultar = Crear("""
            SELECT folio, estado, destino FROM almacen.transferencia WHERE id = @id FOR UPDATE
            """))
        {
            await using var lector = await consultar.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            folio = lector.GetString(0);
            estado = lector.GetString(1);
            destino = lector.GetString(2);
        }

        if (estado is "RECIBIDA" or "CONCILIADA")
        {
            await using var anterior = Crear("""
                SELECT detalle::text FROM almacen.bitacora
                WHERE entidad_id = @id AND entidad = 'transferencia' AND accion = 'TRANSFERENCIA_RECIBIDA'
                """);
            if (await anterior.ExecuteScalarAsync(ct) is string json &&
                JsonSerializer.Deserialize<RegistroRecepcion>(json) is { } registrada &&
                registrada.Recibidas.SequenceEqual(recibidas))
                return registrada.Resultado;

            throw new TransferenciaInvalidaException("La recepcion ya fue registrada con otros datos.");
        }
        if (estado != "DESPACHADA")
            throw new TransferenciaInvalidaException("Solo puede recibirse una transferencia despachada.");

        Guid ubicacion;
        await using (var consultar = Crear("""
            SELECT u.id FROM almacen.ubicacion u
            JOIN almacen.bitacora b ON u.id::text = b.detalle ->> 'DestinoId'
            WHERE b.entidad_id = @id AND b.entidad = 'transferencia'
              AND b.accion = 'TRANSFERENCIA_AUTORIZADA' AND u.activo
            FOR SHARE OF u
            """))
            ubicacion = await consultar.ExecuteScalarAsync(ct) is Guid id
                ? id : throw new TransferenciaInvalidaException("No se encontro una ubicacion de destino habilitada.");

        var enviadas = new Dictionary<(Guid Articulo, Guid? Lote), (Guid Id, decimal Cantidad)>();
        await using (var consultar = Crear("""
            SELECT id, articulo_id, lote_id, cantidad_enviada
            FROM almacen.transferencia_detalle WHERE transferencia_id = @id
            """))
        await using (var lector = await consultar.ExecuteReaderAsync(ct))
            while (await lector.ReadAsync(ct))
                enviadas.Add((lector.GetGuid(1), lector.IsDBNull(2) ? null : lector.GetGuid(2)),
                    (lector.GetGuid(0), lector.GetDecimal(3)));

        if (recibidas.Length != enviadas.Count)
            throw new TransferenciaInvalidaException("Confirma todas las partidas enviadas, incluso las que no llegaron.");

        var diferencias = new List<DiferenciaTransferencia>();
        foreach (var partida in recibidas)
        {
            if (!enviadas.TryGetValue((partida.ArticuloId, partida.LoteId), out var enviada) ||
                partida.CantidadAceptada > enviada.Cantidad)
                throw new TransferenciaInvalidaException("El articulo, lote o cantidad no coincide con el traslado original.");

            var diferencia = enviada.Cantidad - partida.CantidadAceptada;
            if (diferencia > 0 && string.IsNullOrWhiteSpace(partida.Observacion))
                throw new TransferenciaInvalidaException("Registra una observacion por cada diferencia de recepcion.");

            await using (var detalle = Crear("""
                UPDATE almacen.transferencia_detalle SET cantidad_recibida = @cantidad
                WHERE id = @detalle AND transferencia_id = @id
                """))
            {
                detalle.Parameters.AddWithValue("detalle", enviada.Id);
                detalle.Parameters.AddWithValue("cantidad", partida.CantidadAceptada);
                await detalle.ExecuteNonQueryAsync(ct);
            }

            if (partida.CantidadAceptada > 0)
            {
                await using var entrada = Crear("""
                    WITH saldo AS (
                        INSERT INTO almacen.existencia (articulo_id, lote_id, ubicacion_id, cantidad)
                        SELECT d.articulo_id, d.lote_id, @ubicacion, @cantidad
                        FROM almacen.transferencia_detalle d
                        JOIN almacen.articulo a ON a.id = d.articulo_id
                        LEFT JOIN almacen.lote l ON l.id = d.lote_id
                        WHERE d.id = @detalle AND a.activo AND a.tipo <> 'EQUIPO'
                          AND (NOT a.controla_lote OR l.id IS NOT NULL)
                          AND (NOT a.controla_caducidad OR l.caducidad > CURRENT_DATE)
                        ON CONFLICT ON CONSTRAINT ux_existencia DO UPDATE
                        SET cantidad = existencia.cantidad + EXCLUDED.cantidad,
                            version = existencia.version + 1, actualizado_en = now()
                        RETURNING articulo_id, lote_id, ubicacion_id, cantidad
                    )
                    INSERT INTO almacen.movimiento
                        (tipo, articulo_id, lote_id, ubicacion_id, cantidad, saldo_resultante,
                         referencia_tipo, referencia_id, usuario_id)
                    SELECT 'TRASPASO_ENTRADA', articulo_id, lote_id, ubicacion_id, @cantidad,
                           cantidad, 'TRANSFERENCIA', @id, @operador FROM saldo
                    """);
                entrada.Parameters.AddWithValue("ubicacion", ubicacion);
                entrada.Parameters.AddWithValue("detalle", enviada.Id);
                entrada.Parameters.AddWithValue("cantidad", partida.CantidadAceptada);
                if (await entrada.ExecuteNonQueryAsync(ct) != 1)
                    throw new TransferenciaInvalidaException("El articulo o lote no puede aceptarse en el inventario.");
            }

            diferencias.Add(new(partida.ArticuloId, partida.LoteId, enviada.Cantidad,
                partida.CantidadAceptada, diferencia, partida.Observacion));
        }

        estado = diferencias.Any(d => d.Diferencia > 0) ? "RECIBIDA" : "CONCILIADA";
        var resultado = new ResultadoRecepcionTransferencia(folio, estado, diferencias);
        await using var cierre = Crear("""
            UPDATE almacen.transferencia SET estado = @estado WHERE id = @id;
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, 'TRANSFERENCIA_RECIBIDA', 'transferencia', @id, @auditoria);
            INSERT INTO almacen.outbox_evento (agregado_tipo, agregado_id, tipo_evento, payload, correlation_id)
            VALUES ('transferencia', @id, @evento, @payload, @id);
            """);
        cierre.Parameters.AddWithValue("estado", estado);
        cierre.Parameters.AddWithValue("evento", estado == "CONCILIADA"
            ? "almacen.transferencia.conciliada" : "almacen.transferencia.diferencia_detectada");
        cierre.Parameters.AddWithValue("auditoria", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new RegistroRecepcion(recibidas, resultado)));
        cierre.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new { recepcion.TransferenciaId, Destino = destino, Recepcion = resultado }));
        await cierre.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return resultado;
    }

    private sealed record RegistroRecepcion(PartidaRecibidaTransferencia[] Recibidas, ResultadoRecepcionTransferencia Resultado);
}