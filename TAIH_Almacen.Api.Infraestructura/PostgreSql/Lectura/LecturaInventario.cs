using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaInventario(NpgsqlDataSource replica) : ILecturaInventario
{
    public async Task<IReadOnlyList<Existencia>> Consultar(ConsultarInventario consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT a.clave, l.lote, u.clave, v.cantidad, v.reservada,
                   v.cantidad - v.reservada - v.disponible AS no_surtible, v.cuarentena
              FROM almacen.v_existencia_disponible v
              JOIN almacen.articulo a ON a.id = v.articulo_id
              JOIN almacen.ubicacion u ON u.id = v.ubicacion_id
              LEFT JOIN almacen.lote l ON l.id = v.lote_id
             WHERE u.almacen = @almacen
               AND (@clave IS NULL OR a.clave = @clave)
               AND (@lote IS NULL OR l.lote = @lote)
               AND (@ubicacion IS NULL OR u.clave = @ubicacion)
               AND (@estado IS NULL
                    OR (@estado = 'Libre' AND v.disponible > 0)
                    OR (@estado = 'Reservado' AND v.reservada > 0)
                    OR (@estado = 'NoSurtible' AND v.cantidad - v.reservada > v.disponible))
             ORDER BY a.clave, u.clave, l.lote
            """;
        await using var comando = replica.CreateCommand(sql);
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
                filas.GetString(2), filas.GetDecimal(3), filas.GetDecimal(4), filas.GetDecimal(5)) { Cuarentena = filas.GetDecimal(6) });
        }
        return existencias;
    }
}
