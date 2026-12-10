using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class ResolucionMerma(NpgsqlDataSource principal) : IResolucionMerma
{
    public async Task<EstadoMerma?> Resolver(ResolverMerma operacion, CancellationToken ct)
    {
        await using var cn = await principal.OpenConnectionAsync(ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, cn, tx);
            cmd.Parameters.AddWithValue("id", operacion.Id);
            cmd.Parameters.AddWithValue("operador", operacion.Operador);
            return cmd;
        }

        string folio;
        string causa;
        decimal cantidad;
        Guid reportadoPor;
        Guid? autorizadoPor;
        string? disposicion;
        await using (var buscar = Crear("""
            SELECT folio, motivo, cantidad, reportado_por, autorizado_por, disposicion_final
            FROM almacen.merma WHERE id = @id FOR UPDATE
            """))
        {
            await using var lector = await buscar.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;

            folio = lector.GetString(0);
            causa = lector.GetString(1);
            cantidad = lector.GetDecimal(2);
            reportadoPor = lector.GetGuid(3);
            autorizadoPor = lector.IsDBNull(4) ? null : lector.GetGuid(4);
            disposicion = lector.IsDBNull(5) ? null : lector.GetString(5);
        }

        var accion = operacion.Disposicion is null ? "MERMA_BAJA_AUTORIZADA" : "MERMA_DISPOSICION_REGISTRADA";
        await using (var anterior = Crear("""
            SELECT detalle::text FROM almacen.bitacora
            WHERE entidad = 'merma' AND entidad_id = @id AND accion = @accion
            """))
        {
            anterior.Parameters.AddWithValue("accion", accion);
            if (await anterior.ExecuteScalarAsync(ct) is string json)
            {
                if (JsonSerializer.Deserialize<ResolverMerma>(json) == operacion)
                    return Resultado();
                throw new MermaInvalidaException("La etapa ya se registro con datos distintos.");
            }
        }

        if (operacion.Disposicion is null)
        {
            if (operacion.Operador == reportadoPor || autorizadoPor.HasValue)
                throw new MermaInvalidaException("La baja requiere un autorizador distinto de quien reporto.");

            await AplicarBaja();
            await using var aprobar = Crear("UPDATE almacen.merma SET autorizado_por = @operador WHERE id = @id");
            await aprobar.ExecuteNonQueryAsync(ct);
            autorizadoPor = operacion.Operador;
        }
        else
        {
            if (!autorizadoPor.HasValue || disposicion is not null)
                throw new MermaInvalidaException("La disposicion requiere una baja autorizada pendiente.");

            await using var cerrar = Crear("UPDATE almacen.merma SET disposicion_final = @disposicion WHERE id = @id");
            cerrar.Parameters.AddWithValue("disposicion", operacion.Disposicion);
            await cerrar.ExecuteNonQueryAsync(ct);
            disposicion = operacion.Disposicion;
        }

        await using var bitacora = Crear("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, @accion, 'merma', @id, @detalle)
            """);
        bitacora.Parameters.AddWithValue("accion", accion);
        bitacora.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(operacion));
        await bitacora.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Resultado();

        EstadoMerma Resultado() => new(operacion.Id, folio, cantidad, causa,
            disposicion is not null ? "DISPUESTA" : "BAJA_AUTORIZADA", autorizadoPor, disposicion);

        async Task AplicarBaja()
        {
            Guid? retencion = null;
            bool porConteo = false;
            await using (var origen = Crear("""
                SELECT (detalle ->> 'RetencionId')::uuid,
                       (detalle -> 'Solicitud' ->> 'ConteoDetalleId') IS NOT NULL
                FROM almacen.bitacora WHERE entidad = 'merma' AND entidad_id = @id AND accion = 'MERMA_REPORTADA'
                """))
            {
                await using var lector = await origen.ExecuteReaderAsync(ct);
                if (await lector.ReadAsync(ct))
                {
                    retencion = lector.IsDBNull(0) ? null : lector.GetGuid(0);
                    porConteo = lector.GetBoolean(1);
                }
            }
            if (porConteo)
                return;

            if (!retencion.HasValue)
            {
                await using var devolucion = Crear("""
                    SELECT 1 FROM almacen.bitacora
                    WHERE entidad = 'devolucion_area' AND entidad_id = @id AND accion = 'DEVOLUCION_INTERNA'
                      AND detalle ->> 'Resolucion' = 'MERMA'
                    """);
                if (await devolucion.ExecuteScalarAsync(ct) is not null)
                    return;
                throw new MermaInvalidaException("El expediente no identifica una retencion ni un origen verificable.");
            }

            Guid existencia;
            await using (var bloqueo = Crear("""
                SELECT e.id FROM almacen.existencia e
                JOIN almacen.cuarentena c ON c.existencia_id = e.id
                WHERE c.id = @retencion AND c.resuelta_en IS NULL AND c.cantidad = @cantidad
                FOR UPDATE OF e
                """))
            {
                bloqueo.Parameters.AddWithValue("retencion", retencion.Value);
                bloqueo.Parameters.AddWithValue("cantidad", cantidad);
                existencia = await bloqueo.ExecuteScalarAsync(ct) is Guid id
                    ? id : throw new MermaInvalidaException("La retencion ya no esta activa o la cantidad no coincide.");
            }

            await using (var resolver = Crear("""
                UPDATE almacen.cuarentena SET resuelta_en = now(), resuelta_por = @operador,
                    resolucion = 'BAJA_MERMA' WHERE id = @retencion AND resuelta_en IS NULL
                """))
            {
                resolver.Parameters.AddWithValue("retencion", retencion.Value);
                if (await resolver.ExecuteNonQueryAsync(ct) != 1)
                    throw new MermaInvalidaException("La retencion cambio durante el dictamen.");
            }

            await using var baja = Crear("""
                WITH saldo AS (
                    UPDATE almacen.existencia SET cantidad = cantidad - @cantidad,
                        version = version + 1, actualizado_en = now()
                    WHERE id = @existencia AND cantidad >= @cantidad
                    RETURNING articulo_id, lote_id, ubicacion_id, cantidad
                )
                INSERT INTO almacen.movimiento
                    (tipo, articulo_id, lote_id, ubicacion_id, cantidad, saldo_resultante,
                     referencia_tipo, referencia_id, usuario_id)
                SELECT 'MERMA', articulo_id, lote_id, ubicacion_id, @cantidad, cantidad,
                       'MERMA', @id, @operador FROM saldo
                """);
            baja.Parameters.AddWithValue("cantidad", cantidad);
            baja.Parameters.AddWithValue("existencia", existencia);
            if (await baja.ExecuteNonQueryAsync(ct) != 1)
                throw new MermaInvalidaException("El saldo fisico ya no permite aplicar la baja.");
        }
    }
}