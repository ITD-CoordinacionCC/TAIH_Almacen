using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RegistroSolicitudesInsumos(NpgsqlDataSource principal) : IRegistroSolicitudesInsumos
{
    public async Task<ResultadoSolicitudInsumos> Registrar(RecibirSolicitudInsumos solicitud, CancellationToken cancelacion)
    {
        // El esquema v2 limita el folio a 20 caracteres y aún no guarda el ID del borrador.
        // Un folio estable permite devolver el original al reintentar el mismo borrador.
        var folio = "SOL" + solicitud.BorradorId.ToString("N")[..17].ToUpperInvariant();
        await using var conexion = await principal.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);

        var anterior = await BuscarExistente(conexion, transaccion, folio, solicitud, cancelacion);
        if (anterior is not null)
        {
            await transaccion.CommitAsync(cancelacion);
            return anterior;
        }

        await using (var area = new NpgsqlCommand("""
            SELECT 1 FROM almacen.area_ref
            WHERE area_id = @area AND modulo = @modulo AND activo
            FOR SHARE
            """, conexion, transaccion))
        {
            area.Parameters.AddWithValue("area", solicitud.AreaSolicitanteId);
            area.Parameters.AddWithValue("modulo", solicitud.ModuloOrigen);
            if (await area.ExecuteScalarAsync(cancelacion) is null)
                return new(EstadoSolicitudInsumos.AreaNoHabilitada,
                    Observacion: "El área no está habilitada para el módulo de origen.");
        }

        var idsArticulos = new Dictionary<string, Guid>(StringComparer.Ordinal);
        await using (var articulos = new NpgsqlCommand("""
            SELECT id, clave FROM almacen.articulo
            WHERE clave = ANY(@claves) AND activo
            FOR SHARE
            """, conexion, transaccion))
        {
            articulos.Parameters.AddWithValue("claves", solicitud.Partidas.Select(p => p.Clave).ToArray());
            await using var filas = await articulos.ExecuteReaderAsync(cancelacion);
            while (await filas.ReadAsync(cancelacion))
                idsArticulos.Add(filas.GetString(1), filas.GetGuid(0));
        }
        if (idsArticulos.Count != solicitud.Partidas.Count)
            return new(EstadoSolicitudInsumos.ArticulosNoDisponibles,
                Observacion: "Una o más claves de artículo no existen o no están activas.");

        await using var insertar = new NpgsqlCommand("""
            INSERT INTO almacen.requisicion_interna
                (folio, area_solicitante_id, modulo_origen, solicitado_por, prioridad, requerida_para)
            VALUES (@folio, @area, @modulo, @usuario, @prioridad, @fecha)
            ON CONFLICT (folio) DO NOTHING RETURNING id
            """, conexion, transaccion);
        insertar.Parameters.AddWithValue("folio", folio);
        insertar.Parameters.AddWithValue("area", solicitud.AreaSolicitanteId);
        insertar.Parameters.AddWithValue("modulo", solicitud.ModuloOrigen);
        insertar.Parameters.AddWithValue("usuario", solicitud.SolicitadoPor);
        insertar.Parameters.AddWithValue("prioridad", solicitud.Prioridad);
        AgregarFecha(insertar, solicitud.RequeridaPara);
        var nuevoId = (Guid?)await insertar.ExecuteScalarAsync(cancelacion);
        if (nuevoId is not Guid id)
        {
            var concurrente = await BuscarExistente(conexion, transaccion, folio, solicitud, cancelacion);
            await transaccion.CommitAsync(cancelacion);
            return concurrente ?? throw new InvalidOperationException("No se pudo recuperar la solicitud existente.");
        }

        foreach (var partida in solicitud.Partidas)
        {
            await using var detalle = new NpgsqlCommand("""
                INSERT INTO almacen.requisicion_detalle
                    (requisicion_id, articulo_id, cantidad_solicitada)
                VALUES (@requisicion, @articulo, @cantidad)
                """, conexion, transaccion);
            detalle.Parameters.AddWithValue("requisicion", id);
            detalle.Parameters.AddWithValue("articulo", idsArticulos[partida.Clave]);
            detalle.Parameters.AddWithValue("cantidad", partida.Cantidad);
            await detalle.ExecuteNonQueryAsync(cancelacion);
        }

        await transaccion.CommitAsync(cancelacion);
        return new(EstadoSolicitudInsumos.Creada, id, folio);
    }

    private static void AgregarFecha(NpgsqlCommand comando, DateTimeOffset? fecha)
    {
        comando.Parameters.AddWithValue("fecha", NpgsqlTypes.NpgsqlDbType.TimestampTz,
            (object?)fecha?.UtcDateTime ?? DBNull.Value);
    }

    private static async Task<ResultadoSolicitudInsumos?> BuscarExistente(
        NpgsqlConnection conexion, NpgsqlTransaction transaccion, string folio,
        RecibirSolicitudInsumos solicitud, CancellationToken cancelacion)
    {
        await using var buscar = new NpgsqlCommand("""
            SELECT id, area_solicitante_id, modulo_origen, solicitado_por, prioridad,
                   requerida_para IS NOT DISTINCT FROM @fecha
            FROM almacen.requisicion_interna WHERE folio = @folio
            """, conexion, transaccion);
        buscar.Parameters.AddWithValue("folio", folio);
        AgregarFecha(buscar, solicitud.RequeridaPara);
        Guid id;
        bool igual;
        await using (var filas = await buscar.ExecuteReaderAsync(cancelacion))
        {
            if (!await filas.ReadAsync(cancelacion)) return null;
            id = filas.GetGuid(0);
            igual = filas.GetGuid(1) == solicitud.AreaSolicitanteId &&
                filas.GetString(2) == solicitud.ModuloOrigen &&
                filas.GetGuid(3) == solicitud.SolicitadoPor &&
                filas.GetString(4) == solicitud.Prioridad && filas.GetBoolean(5);
        }

        await using var detalles = new NpgsqlCommand("""
            SELECT a.clave, d.cantidad_solicitada
            FROM almacen.requisicion_detalle d
            JOIN almacen.articulo a ON a.id = d.articulo_id
            WHERE d.requisicion_id = @id
            """, conexion, transaccion);
        detalles.Parameters.AddWithValue("id", id);
        var partidas = new Dictionary<string, decimal>(StringComparer.Ordinal);
        await using (var filas = await detalles.ExecuteReaderAsync(cancelacion))
            while (await filas.ReadAsync(cancelacion))
                partidas.Add(filas.GetString(0), filas.GetDecimal(1));

        igual = igual && partidas.Count == solicitud.Partidas.Count &&
            solicitud.Partidas.All(p => partidas.TryGetValue(p.Clave, out var cantidad) && cantidad == p.Cantidad);
        return igual
            ? new(EstadoSolicitudInsumos.Existente, id, folio)
            : new(EstadoSolicitudInsumos.Conflicto, Observacion: "El borrador ya se recibió con datos diferentes.");
    }
}
