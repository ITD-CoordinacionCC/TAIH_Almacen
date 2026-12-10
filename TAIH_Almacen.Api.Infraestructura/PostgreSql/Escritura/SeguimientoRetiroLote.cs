using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroSeguimientoRetiroLote(NpgsqlDataSource principal) : ISeguimientoRetiroLote
{
    public async Task<SeguimientoRetiroLote?> Gestionar(GestionarRetiroLote gestion, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("lote", gestion.LoteId);
            cmd.Parameters.AddWithValue("operador", gestion.Operador);
            return cmd;
        }

        await using (var lote = Crear("SELECT id FROM almacen.lote WHERE id = @lote FOR NO KEY UPDATE"))
            if (await lote.ExecuteScalarAsync(ct) is null)
                return null;

        bool cerrado;
        await using (var estado = Crear("""
            SELECT EXISTS (SELECT 1 FROM almacen.bitacora WHERE entidad = 'lote'
                       AND entidad_id = @lote AND accion = 'RETIRO_LOTE_CERRADO')
            WHERE EXISTS (SELECT 1 FROM almacen.bitacora WHERE entidad = 'lote'
                       AND entidad_id = @lote AND accion = 'RETIRO_LOTE_INICIADO')
            """))
        {
            if (await estado.ExecuteScalarAsync(ct) is not bool existe)
                return null;
            cerrado = existe;
        }

        var destinos = new List<DestinoRetiroLote>();
        await using (var consulta = Crear("""
            SELECT d.id, s.folio, s.area_destino_id, d.cantidad,
                   COALESCE((b.detalle ->> 'Localizada')::numeric, 0),
                   COALESCE(r.recuperada, 0), COALESCE((b.detalle ->> 'Utilizada')::numeric, 0)
            FROM almacen.salida_detalle d
            JOIN almacen.salida s ON s.id = d.salida_id
            LEFT JOIN LATERAL (
                SELECT detalle FROM almacen.bitacora
                WHERE entidad = 'lote' AND entidad_id = @lote AND accion = 'RETIRO_DESTINO_CONFIRMADO'
                  AND detalle ->> 'PartidaSalidaId' = d.id::text
                ORDER BY id DESC LIMIT 1
            ) b ON true
            LEFT JOIN LATERAL (
                SELECT SUM(v.cantidad) AS recuperada
                FROM almacen.bitacora a JOIN almacen.devolucion_area v ON v.id = a.entidad_id
                WHERE a.entidad = 'devolucion_area' AND a.accion = 'DEVOLUCION_INTERNA'
                  AND a.detalle ->> 'partidaSalidaId' = d.id::text
            ) r ON true
            WHERE d.lote_id = @lote AND s.tipo = 'SURTIMIENTO'
            ORDER BY s.folio, d.id
            """))
        await using (var filas = await consulta.ExecuteReaderAsync(ct))
            while (await filas.ReadAsync(ct))
            {
                var enviada = filas.GetDecimal(3);
                var recuperada = filas.GetDecimal(5);
                var utilizada = filas.GetDecimal(6);
                destinos.Add(new(filas.GetGuid(0), filas.GetString(1), filas.IsDBNull(2) ? null : filas.GetGuid(2),
                    enviada, Math.Min(filas.GetDecimal(4), Math.Max(0, enviada - recuperada - utilizada)),
                    recuperada, utilizada, Math.Max(0, enviada - recuperada - utilizada)));
            }

        if (gestion.Confirmacion is { } confirmacion)
        {
            if (cerrado)
                throw new RetiroInvalidoException("El expediente ya esta cerrado.");

            var indice = destinos.FindIndex(d => d.PartidaSalidaId == confirmacion.PartidaSalidaId);
            if (indice < 0)
                throw new RetiroInvalidoException("La partida no corresponde a un destino de este lote.");

            var destino = destinos[indice];
            if (confirmacion.Localizada + confirmacion.Utilizada + destino.Recuperada > destino.Enviada)
                throw new RetiroInvalidoException("La confirmacion supera lo distribuido al destino.");

            await AgregarAuditoria("RETIRO_DESTINO_CONFIRMADO", confirmacion);
            destinos[indice] = destino with
            {
                Localizada = confirmacion.Localizada, Utilizada = confirmacion.Utilizada,
                Pendiente = destino.Enviada - destino.Recuperada - confirmacion.Utilizada
            };
        }

        if (gestion.EvidenciaCierre is { } evidencia && !cerrado)
        {
            if (destinos.Any(d => d.Pendiente > 0))
                throw new RetiroInvalidoException("Hay unidades distribuidas pendientes de recuperar o justificar.");

            await using var traslados = Crear("""
                SELECT EXISTS (
                    SELECT 1 FROM almacen.transferencia_detalle d
                    JOIN almacen.transferencia t ON t.id = d.transferencia_id
                    WHERE d.lote_id = @lote AND t.estado IN ('DESPACHADA','RECIBIDA')
                )
                """);
            if (await traslados.ExecuteScalarAsync(ct) is true)
                throw new RetiroInvalidoException("Hay transferencias del lote pendientes de conciliar.");

            await AgregarAuditoria("RETIRO_LOTE_CERRADO", new { Evidencia = evidencia, gestion.Operador });
            cerrado = true;
        }

        await tx.CommitAsync(ct);
        return new(gestion.LoteId, cerrado ? "CERRADO" : "ABIERTO", destinos);

        async Task AgregarAuditoria(string accion, object detalle)
        {
            await using var auditoria = Crear("""
                INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
                VALUES (@operador, @accion, 'lote', @lote, @detalle)
                """);
            auditoria.Parameters.AddWithValue("accion", accion);
            auditoria.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(detalle));
            await auditoria.ExecuteNonQueryAsync(ct);
        }
    }
}