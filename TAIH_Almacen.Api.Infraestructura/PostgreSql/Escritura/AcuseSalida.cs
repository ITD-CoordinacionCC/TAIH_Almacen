using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class AcuseSalida(NpgsqlDataSource principal) : IAcuseSalida
{
    private sealed record RegistroAcuse(PartidaAcuse[] Partidas, ResultadoAcuse Resultado);

    public async Task<ResultadoAcuse?> Confirmar(ConfirmarAcuseSalida acuse, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);
        var partidas = acuse.Partidas.OrderBy(p => p.PartidaSalidaId).ToArray();

        Guid id;
        Guid solicitud;
        bool confirmado;
        await using (var buscar = new NpgsqlCommand("""
            SELECT id, requisicion_id, recibido_en IS NOT NULL FROM almacen.salida
            WHERE folio = @folio AND area_destino_id = @area AND tipo = 'SURTIMIENTO'
            """, cn, tx))
        {
            buscar.Parameters.AddWithValue("folio", acuse.FolioSalida);
            buscar.Parameters.AddWithValue("area", acuse.AreaId);
            await using var lector = await buscar.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            id = lector.GetGuid(0);
            solicitud = lector.GetGuid(1);
        }

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("solicitud", solicitud);
            cmd.Parameters.AddWithValue("receptor", acuse.Receptor);
            return cmd;
        }

        await using (var bloqueo = Crear("SELECT id FROM almacen.requisicion_interna WHERE id = @solicitud FOR UPDATE"))
            await bloqueo.ExecuteScalarAsync(ct);
        await using (var bloqueo = Crear("SELECT recibido_en IS NOT NULL FROM almacen.salida WHERE id = @id FOR UPDATE"))
            confirmado = await bloqueo.ExecuteScalarAsync(ct) is true;

        if (confirmado)
        {
            await using var anterior = Crear("""
                SELECT detalle::text FROM almacen.bitacora
                WHERE entidad_id = @id AND entidad = 'salida' AND accion = 'ACUSE_SALIDA'
                """);
            if (await anterior.ExecuteScalarAsync(ct) is string json &&
                JsonSerializer.Deserialize<RegistroAcuse>(json) is { } registro &&
                registro.Partidas.SequenceEqual(partidas))
                return registro.Resultado;
            throw new AcuseInvalidoException("La salida ya tiene un acuse registrado.");
        }

        var enviadas = new Dictionary<Guid, decimal>();
        await using (var detalle = Crear("SELECT id, cantidad FROM almacen.salida_detalle WHERE salida_id = @id"))
        await using (var lector = await detalle.ExecuteReaderAsync(ct))
            while (await lector.ReadAsync(ct))
                enviadas.Add(lector.GetGuid(0), lector.GetDecimal(1));

        if (enviadas.Count != partidas.Length || partidas.Any(p =>
            !enviadas.TryGetValue(p.PartidaSalidaId, out var cantidad) || p.Aceptada + p.Rechazada != cantidad))
            throw new AcuseInvalidoException("Cada partida debe justificar la cantidad despachada completa.");

        DateTime fecha;
        await using (var actualizar = Crear("""
            UPDATE almacen.salida SET recibido_por = @receptor, recibido_en = now()
            WHERE id = @id RETURNING recibido_en
            """))
            fecha = (DateTime)(await actualizar.ExecuteScalarAsync(ct))!;

        var resultado = new ResultadoAcuse(acuse.FolioSalida, fecha,
            partidas.Sum(p => p.Aceptada), partidas.Sum(p => p.Rechazada));
        await using (var auditoria = Crear("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@receptor, 'ACUSE_SALIDA', 'salida', @id, @detalle)
            """))
        {
            auditoria.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
                JsonSerializer.Serialize(new RegistroAcuse(partidas, resultado)));
            await auditoria.ExecuteNonQueryAsync(ct);
        }

        await using (var cerrar = Crear("""
            UPDATE almacen.requisicion_interna SET estado = 'RECIBIDA'
            WHERE id = @solicitud AND estado = 'SURTIDA' AND NOT EXISTS (
                SELECT 1 FROM almacen.salida s WHERE s.requisicion_id = @solicitud
                  AND s.tipo = 'SURTIMIENTO' AND (s.recibido_en IS NULL OR EXISTS (
                    SELECT 1 FROM almacen.bitacora b
                    WHERE b.entidad_id = s.id AND b.entidad = 'salida' AND b.accion = 'ACUSE_SALIDA'
                      AND (b.detalle -> 'Resultado' ->> 'Rechazada')::numeric > 0
                  ))
            )
            """))
            await cerrar.ExecuteNonQueryAsync(ct);

        await tx.CommitAsync(ct);
        return resultado;
    }
}