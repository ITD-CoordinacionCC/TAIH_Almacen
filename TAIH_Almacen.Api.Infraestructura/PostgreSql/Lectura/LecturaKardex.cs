using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaKardex(NpgsqlDataSource replica) : ILecturaKardex
{
    public async Task<ResumenKardex> Consultar(ConsultarKardex consulta, CancellationToken cancellationToken)
    {
        // Mantener el saldo de arranque y las partidas en la misma instantánea de la réplica.
        await using var cmd = replica.CreateCommand("""
            WITH serie AS NOT MATERIALIZED (
                SELECT * FROM almacen.movimiento WHERE articulo_id=@art AND ubicacion_id=@ubi
                  AND lote_id IS NOT DISTINCT FROM @lote
            ), inicial AS (
                SELECT coalesce(
                    (SELECT saldo_resultante FROM serie WHERE ocurrido_en<@desde ORDER BY ocurrido_en DESC,id DESC LIMIT 1),
                    (SELECT saldo_resultante - CASE WHEN tipo IN ('SALIDA','MERMA','TRASPASO_SALIDA','AJUSTE_NEGATIVO')
                        THEN -cantidad ELSE cantidad END FROM serie ORDER BY ocurrido_en,id LIMIT 1), 0) saldo
            )
            SELECT i.saldo,m.id,m.ocurrido_en,m.tipo,m.cantidad,m.saldo_resultante,m.referencia_tipo,m.referencia_id,m.compensa_id
            FROM inicial i LEFT JOIN serie m ON m.ocurrido_en>=@desde AND m.ocurrido_en<@hasta
            ORDER BY m.ocurrido_en,m.id
            """);
        cmd.Parameters.AddWithValue("art", consulta.Articulo);
        cmd.Parameters.AddWithValue("ubi", consulta.Ubicacion);
        cmd.Parameters.AddWithValue("lote", NpgsqlDbType.Uuid, (object?)consulta.Lote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("desde", consulta.Desde.ToUniversalTime());
        cmd.Parameters.AddWithValue("hasta", consulta.Hasta.ToUniversalTime());
        decimal inicial = 0, entradas = 0, salidas = 0, ajustes = 0;
        var movimientos = new List<MovimientoKardex>();
        await using var filas = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await filas.ReadAsync(cancellationToken))
        {
            inicial = filas.GetDecimal(0);
            if (filas.IsDBNull(1)) continue;
            var tipo = filas.GetString(3);
            var cantidad = filas.GetDecimal(4);
            switch (tipo)
            {
                case "AJUSTE_NEGATIVO": ajustes -= cantidad; break;
                case "AJUSTE_POSITIVO": ajustes += cantidad; break;
                case "SALIDA": case "MERMA": case "TRASPASO_SALIDA": salidas += cantidad; break;
                default: entradas += cantidad; break;
            }
            movimientos.Add(new(filas.GetInt64(1), filas.GetFieldValue<DateTimeOffset>(2), tipo, cantidad,
                filas.GetDecimal(5), filas.GetString(6), filas.GetGuid(7), filas.IsDBNull(8) ? null : filas.GetInt64(8)));
        }
        return new(inicial, entradas, salidas, ajustes, inicial + entradas - salidas + ajustes, movimientos);
    }

    public async Task<JsonElement?> Comprobante(long id, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT jsonb_build_object('movimiento',to_jsonb(m),'documento',CASE m.referencia_tipo
                WHEN 'SALDO_INICIAL' THEN (SELECT to_jsonb(a) FROM almacen.acta_apertura a WHERE a.id=m.referencia_id)
                WHEN 'RECEPCION' THEN (SELECT to_jsonb(r) FROM almacen.recepcion r WHERE r.id=m.referencia_id)
                WHEN 'SALIDA' THEN (SELECT to_jsonb(s) FROM almacen.salida s WHERE s.id=m.referencia_id)
                WHEN 'CONTEO' THEN (SELECT to_jsonb(c) FROM almacen.conteo_fisico c WHERE c.id=m.referencia_id)
                WHEN 'MERMA' THEN (SELECT to_jsonb(b) FROM almacen.merma b WHERE b.id=m.referencia_id)
                WHEN 'DEVOLUCION' THEN (SELECT to_jsonb(d) FROM almacen.devolucion_area d WHERE d.id=m.referencia_id)
                WHEN 'TRANSFERENCIA' THEN (SELECT to_jsonb(t) FROM almacen.transferencia t WHERE t.id=m.referencia_id)
                END)::text FROM almacen.movimiento m WHERE id=@id
            """);
        cmd.Parameters.AddWithValue("id", id);
        var json = await cmd.ExecuteScalarAsync(cancellationToken) as string;
        return json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);
    }
}
