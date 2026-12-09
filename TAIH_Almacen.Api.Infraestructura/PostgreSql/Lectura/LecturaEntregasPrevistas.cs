using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaEntregasPrevistas(NpgsqlDataSource replica) : ILecturaEntregasPrevistas
{
    public async Task<EntregaPrevista?> Consultar(ConsultarEntregaPrevista consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT e.id, e.referencia, e.proveedor_id, e.prevista_para, e.estado, d.articulo_id, d.cantidad
            FROM almacen.entrega_prevista e LEFT JOIN almacen.entrega_prevista_detalle d ON d.entrega_id = e.id
            WHERE e.referencia = @referencia ORDER BY d.articulo_id
            """;
        await using var cmd = replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("referencia", consulta.Referencia);
        await using var filas = await cmd.ExecuteReaderAsync(cancelacion);
        EntregaPrevista? entrega = null;
        var partidas = new List<DetalleEntregaPrevista>();
        while (await filas.ReadAsync(cancelacion))
        {
            entrega ??= new(filas.GetGuid(0), filas.GetString(1), filas.IsDBNull(2) ? null : filas.GetGuid(2), filas.GetFieldValue<DateTimeOffset>(3), filas.GetString(4), partidas);
            if (!filas.IsDBNull(5)) partidas.Add(new(filas.GetGuid(5), filas.GetDecimal(6)));
        }
        return entrega;
    }
}
