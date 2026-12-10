using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

// Una base v2 corresponde a una sola unidad medica, configurada en la API.
public sealed class LecturaInventarioV2(NpgsqlDataSource replica, string unidadMedica) : ILecturaInventario
{
    public async Task<IReadOnlyList<Existencia>> Consultar(ConsultarInventario consulta, CancellationToken cancelacion)
    {
        if (!string.Equals(consulta.Unidad, unidadMedica, StringComparison.Ordinal))
            throw new UnidadInventarioDistintaException();
        const string sql = """
            SELECT a.clave, l.lote, u.clave, e.cantidad, e.reservada,
                   greatest(e.cantidad - e.reservada - e.disponible, 0), e.cuarentena
              FROM almacen.v_existencia_disponible e
              JOIN almacen.articulo a ON a.id = e.articulo_id
              JOIN almacen.ubicacion u ON u.id = e.ubicacion_id
              LEFT JOIN almacen.lote l ON l.id = e.lote_id
             WHERE u.almacen = @almacen
               AND (@clave IS NULL OR a.clave = @clave)
               AND (@lote IS NULL OR l.lote = @lote)
               AND (@ubicacion IS NULL OR u.clave = @ubicacion)
               AND (@estado IS NULL
                    OR (@estado = 'Libre' AND e.disponible > 0)
                    OR (@estado = 'Reservado' AND e.reservada > 0)
                    OR (@estado = 'NoSurtible' AND e.cantidad - e.reservada - e.disponible > 0))
             ORDER BY a.clave, u.clave, l.lote
            """;
        await using var cmd = replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("almacen", consulta.Almacen);
        cmd.Parameters.AddWithValue("clave", NpgsqlDbType.Text, (object?)consulta.Clave ?? DBNull.Value);
        cmd.Parameters.AddWithValue("lote", NpgsqlDbType.Text, (object?)consulta.Lote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ubicacion", NpgsqlDbType.Text, (object?)consulta.Ubicacion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("estado", NpgsqlDbType.Text, (object?)consulta.Estado?.ToString() ?? DBNull.Value);
        await using var filas = await cmd.ExecuteReaderAsync(cancelacion);
        var resultado = new List<Existencia>();
        while (await filas.ReadAsync(cancelacion))
            resultado.Add(new(filas.GetString(0), filas.IsDBNull(1) ? null : filas.GetString(1), filas.GetString(2),
                filas.GetDecimal(3), filas.GetDecimal(4), filas.GetDecimal(5), filas.GetDecimal(6)));
        return resultado;
    }
}
