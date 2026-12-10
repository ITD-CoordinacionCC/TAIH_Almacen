using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroMerma(NpgsqlDataSource principal) : IRegistroMerma
{
    public async Task<MermaReportada?> Reportar(ReportarMerma reporte, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("id", reporte.OperacionId);
            cmd.Parameters.AddWithValue("conteo", NpgsqlDbType.Uuid, (object?)reporte.ConteoDetalleId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("existencia", reporte.ExistenciaId);
            return cmd;
        }

        await using (var bloquear = Crear("SELECT pg_advisory_xact_lock(hashtextextended(CAST(@id AS text), 30))"))
            await bloquear.ExecuteNonQueryAsync(ct);

        await using (var anterior = Crear("""
            SELECT detalle::text FROM almacen.bitacora
            WHERE entidad_id = @id AND entidad = 'merma' AND accion = 'MERMA_REPORTADA'
            """))
        {
            if (await anterior.ExecuteScalarAsync(ct) is string json)
            {
                var registro = JsonSerializer.Deserialize<Expediente>(json);
                if (registro?.Solicitud == reporte)
                    return registro.Resultado;
                throw new MermaInvalidaException("La operacion ya se uso con datos distintos.");
            }
        }

        if (reporte.ConteoDetalleId.HasValue)
        {
            await using (var conteo = Crear("""
                SELECT -d.diferencia FROM almacen.conteo_detalle d
                JOIN almacen.existencia e ON d.articulo_id = e.articulo_id
                  AND d.lote_id IS NOT DISTINCT FROM e.lote_id AND d.ubicacion_id = e.ubicacion_id
                WHERE d.id = @conteo AND e.id = @existencia AND d.diferencia < 0
                FOR UPDATE OF d
                """))
            {
                if (await conteo.ExecuteScalarAsync(ct) is not decimal faltante || reporte.Cantidad != faltante)
                    throw new MermaInvalidaException("El reporte debe corresponder a la perdida registrada en el conteo.");
            }

            await using var vinculo = Crear("""
                SELECT 1 FROM almacen.bitacora WHERE entidad = 'merma' AND accion = 'MERMA_REPORTADA'
                  AND detalle -> 'Solicitud' ->> 'ConteoDetalleId' = CAST(@conteo AS text)
                """);
            if (await vinculo.ExecuteScalarAsync(ct) is not null)
                throw new MermaInvalidaException("La diferencia del conteo ya tiene un expediente de merma.");
        }

        await using (var existencia = Crear("""
            SELECT e.id FROM almacen.existencia e JOIN almacen.articulo a ON a.id = e.articulo_id
            WHERE e.id = @existencia AND a.tipo <> 'EQUIPO' FOR UPDATE OF e
            """))
            if (await existencia.ExecuteScalarAsync(ct) is null)
                return null;

        Guid? retencion = null;
        if (!reporte.ConteoDetalleId.HasValue)
        {
            await using var retener = Crear("""
                INSERT INTO almacen.cuarentena (existencia_id, cantidad, motivo, registrado_por)
                SELECT e.id, @cantidad, @motivo, @operador
                FROM almacen.v_existencia_disponible e WHERE e.id = @existencia
                  AND e.cantidad - e.reservada - e.cuarentena >= @cantidad
                RETURNING id
                """);
            retener.Parameters.AddWithValue("cantidad", reporte.Cantidad);
            retener.Parameters.AddWithValue("motivo", reporte.Observacion);
            retener.Parameters.AddWithValue("operador", reporte.Operador);
            retencion = await retener.ExecuteScalarAsync(ct) is Guid id
                ? id : throw new MermaInvalidaException("No hay cantidad sin otros bloqueos para retirar de disponibilidad.");
        }

        var folio = $"MER-{reporte.OperacionId:N}"[..20].ToUpperInvariant();
        await using (var alta = Crear("""
            INSERT INTO almacen.merma
                (id, folio, articulo_id, lote_id, ubicacion_id, cantidad, motivo, descripcion, reportado_por)
            SELECT @id, @folio, articulo_id, lote_id, ubicacion_id, @cantidad, @causa, @descripcion, @operador
            FROM almacen.existencia WHERE id = @existencia ON CONFLICT DO NOTHING
            """))
        {
            alta.Parameters.AddWithValue("folio", folio);
            alta.Parameters.AddWithValue("cantidad", reporte.Cantidad);
            alta.Parameters.AddWithValue("causa", reporte.Causa);
            alta.Parameters.AddWithValue("descripcion", reporte.Observacion);
            alta.Parameters.AddWithValue("operador", reporte.Operador);
            if (await alta.ExecuteNonQueryAsync(ct) != 1)
                throw new MermaInvalidaException("El identificador o folio de merma ya existe.");
        }

        var resultado = new MermaReportada(reporte.OperacionId, folio, reporte.ConteoDetalleId,
            retencion.HasValue ? reporte.Cantidad : 0, "PENDIENTE_DICTAMEN");
        await using var auditoria = Crear("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, 'MERMA_REPORTADA', 'merma', @id, @detalle)
            """);
        auditoria.Parameters.AddWithValue("operador", reporte.Operador);
        auditoria.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(new Expediente(reporte, resultado, retencion)));
        await auditoria.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return resultado;
    }

    private sealed record Expediente(ReportarMerma Solicitud, MermaReportada Resultado, Guid? RetencionId);
}