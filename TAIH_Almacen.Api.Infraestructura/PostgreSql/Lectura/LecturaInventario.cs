using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaInventario(NpgsqlDataSource replica) : ILecturaInventario
{
    public async Task<IReadOnlyList<Existencia>> Consultar(ConsultarInventario consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT clave, lote, ubicacion, fisico, reservado, no_surtible
              FROM almacen.existencia
             WHERE unidad = @unidad AND almacen = @almacen
               AND (@clave IS NULL OR clave = @clave)
               AND (@lote IS NULL OR lote = @lote)
               AND (@ubicacion IS NULL OR ubicacion = @ubicacion)
               AND (@estado IS NULL
                    OR (@estado = 'Libre' AND fisico > reservado + no_surtible)
                    OR (@estado = 'Reservado' AND reservado > 0)
                    OR (@estado = 'NoSurtible' AND no_surtible > 0))
             ORDER BY clave, ubicacion, lote
            """;
        await using var comando = replica.CreateCommand(sql);
        comando.Parameters.AddWithValue("unidad", consulta.Unidad);
        comando.Parameters.AddWithValue("almacen", consulta.Almacen);
        comando.Parameters.AddWithValue("clave", NpgsqlDbType.Text, (object?)consulta.Clave ?? DBNull.Value);
        comando.Parameters.AddWithValue("lote", NpgsqlDbType.Text, (object?)consulta.Lote ?? DBNull.Value);
        comando.Parameters.AddWithValue("ubicacion", NpgsqlDbType.Text, (object?)consulta.Ubicacion ?? DBNull.Value);
        comando.Parameters.AddWithValue("estado", NpgsqlDbType.Text, (object?)consulta.Estado?.ToString() ?? DBNull.Value);
        await using var filas = await comando.ExecuteReaderAsync(cancelacion);
        var existencias = new List<Existencia>();
        while (await filas.ReadAsync(cancelacion))
        {
            existencias.Add(new Existencia(filas.GetString(0), filas.IsDBNull(1) ? null : filas.GetString(1),
                filas.GetString(2), filas.GetDecimal(3), filas.GetDecimal(4), filas.GetDecimal(5)));
        }
        return existencias;
    }
}
