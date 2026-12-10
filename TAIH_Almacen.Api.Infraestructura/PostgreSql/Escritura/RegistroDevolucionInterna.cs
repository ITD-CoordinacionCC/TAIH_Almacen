using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroDevolucionInterna(NpgsqlDataSource principal) : IRegistroDevolucionInterna
{
    public async Task<DevolucionInternaResultado?> Registrar(RegistrarDevolucionInterna devolucion, CancellationToken ct)
    {
        await using var conexion = await principal.OpenConnectionAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);

        NpgsqlCommand Crear(string sql)
        {
            var cmd = new NpgsqlCommand(sql, conexion, tx);
            cmd.Parameters.AddWithValue("partida", devolucion.PartidaSalidaId);
            cmd.Parameters.AddWithValue("id", devolucion.OperacionId);
            cmd.Parameters.AddWithValue("operador", devolucion.Operador);
            cmd.Parameters.AddWithValue("cantidad", devolucion.Cantidad);
            cmd.Parameters.AddWithValue("motivo", devolucion.Motivo);
            return cmd;
        }

        string folio;
        decimal entregada;
        bool apta;
        bool ubicacionActiva;
        var reintegro = devolucion.Resolucion == "REINTEGRO";
        await using (var origen = Crear("""
            SELECT s.folio, d.cantidad,
                   a.activo AND u.activo AND a.tipo <> 'EQUIPO'
                     AND (NOT a.controla_lote OR d.lote_id IS NOT NULL)
                     AND (NOT a.controla_caducidad OR COALESCE(l.caducidad > CURRENT_DATE, false)),
                   u.activo
            FROM almacen.salida_detalle d
            JOIN almacen.salida s ON s.id = d.salida_id
            JOIN almacen.articulo a ON a.id = d.articulo_id
            JOIN almacen.ubicacion u ON u.id = d.ubicacion_id
            LEFT JOIN almacen.lote l ON l.id = d.lote_id
            WHERE d.id = @partida AND s.tipo = 'SURTIMIENTO' AND s.area_destino_id IS NOT NULL
            FOR UPDATE OF d
            """))
        {
            await using var lector = await origen.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            folio = lector.GetString(0);
            entregada = lector.GetDecimal(1);
            apta = lector.GetBoolean(2);
            ubicacionActiva = lector.GetBoolean(3);
        }

        if (reintegro && (!apta || devolucion.Condicion != "SELLADO"))
            throw new DevolucionInvalidaException("El material no cumple las condiciones para reintegrarse a disponible.");
        if (devolucion.Resolucion == "CUARENTENA" && !ubicacionActiva)
            throw new DevolucionInvalidaException("La ubicacion original no esta activa para recibir material.");

        decimal devuelta;
        await using (var acumulada = Crear("""
            SELECT COALESCE(SUM(d.cantidad), 0)
            FROM almacen.bitacora b JOIN almacen.devolucion_area d ON d.id = b.entidad_id
            WHERE b.entidad = 'devolucion_area' AND b.accion = 'DEVOLUCION_INTERNA'
              AND b.detalle ->> 'partidaSalidaId' = CAST(@partida AS text)
            """))
            devuelta = (decimal)(await acumulada.ExecuteScalarAsync(ct))!;
        if (devolucion.Cantidad > entregada - devuelta)
            throw new DevolucionInvalidaException("La cantidad excede el saldo que se puede devolver de esta salida.");

        await using (var registro = Crear("""
            INSERT INTO almacen.devolucion_area
                (id, area_id, articulo_id, lote_id, cantidad, motivo, reintegrable, recibido_por)
            SELECT @id, s.area_destino_id, d.articulo_id, d.lote_id, @cantidad, @motivo, @reintegro, @operador
            FROM almacen.salida_detalle d JOIN almacen.salida s ON s.id = d.salida_id
            WHERE d.id = @partida ON CONFLICT (id) DO NOTHING
            """))
        {
            registro.Parameters.AddWithValue("reintegro", reintegro);
            if (await registro.ExecuteNonQueryAsync(ct) != 1)
                throw new DevolucionInvalidaException("La operacion de devolucion ya se registro.");
        }

        if (devolucion.Resolucion == "MERMA")
        {
            await using var merma = Crear("""
                INSERT INTO almacen.merma
                    (id, folio, articulo_id, lote_id, ubicacion_id, cantidad, motivo, descripcion, reportado_por)
                SELECT @id, @folio, articulo_id, lote_id, ubicacion_id, @cantidad, 'OTRO', @motivo, @operador
                FROM almacen.salida_detalle WHERE id = @partida ON CONFLICT DO NOTHING
                """);
            merma.Parameters.AddWithValue("folio", $"MER-{devolucion.OperacionId:N}"[..20].ToUpperInvariant());
            if (await merma.ExecuteNonQueryAsync(ct) != 1)
                throw new DevolucionInvalidaException("El folio o identificador de merma ya existe.");
        }
        else
        {
            Guid existencia;
            await using (var actualizar = Crear("""
                INSERT INTO almacen.existencia (articulo_id, lote_id, ubicacion_id, cantidad)
                SELECT articulo_id, lote_id, ubicacion_id, @cantidad
                FROM almacen.salida_detalle WHERE id = @partida
                ON CONFLICT ON CONSTRAINT ux_existencia DO UPDATE
                SET cantidad = existencia.cantidad + EXCLUDED.cantidad,
                    version = existencia.version + 1, actualizado_en = now()
                RETURNING id
                """))
                existencia = (Guid)(await actualizar.ExecuteScalarAsync(ct))!;

            if (!reintegro)
            {
                await using var retener = Crear("""
                    INSERT INTO almacen.cuarentena
                        (existencia_id, cantidad, motivo, registrado_por)
                    VALUES (@existencia, @cantidad, @motivo, @operador)
                    """);
                retener.Parameters.AddWithValue("existencia", existencia);
                await retener.ExecuteNonQueryAsync(ct);
            }

            await using var movimiento = Crear("""
                INSERT INTO almacen.movimiento
                    (tipo, articulo_id, lote_id, ubicacion_id, cantidad, saldo_resultante,
                     referencia_tipo, referencia_id, usuario_id)
                SELECT 'DEVOLUCION_AREA', articulo_id, lote_id, ubicacion_id, @cantidad, cantidad,
                       'DEVOLUCION', @id, @operador
                FROM almacen.existencia WHERE id = @existencia
                """);
            movimiento.Parameters.AddWithValue("existencia", existencia);
            await movimiento.ExecuteNonQueryAsync(ct);
        }

        await using var auditoria = Crear("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@operador, 'DEVOLUCION_INTERNA', 'devolucion_area', @id, @detalle)
            """);
        auditoria.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(new
        {
            partidaSalidaId = devolucion.PartidaSalidaId,
            folioSalida = folio,
            devolucion.Condicion,
            devolucion.Resolucion,
            devolucion.Motivo
        }));
        await auditoria.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return new(devolucion.OperacionId, folio, devolucion.Cantidad,
            entregada - devuelta - devolucion.Cantidad, devolucion.Resolucion);
    }
}