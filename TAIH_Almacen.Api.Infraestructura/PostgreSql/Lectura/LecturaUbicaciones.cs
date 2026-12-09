using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaUbicaciones(NpgsqlDataSource replica) : ILecturaUbicaciones
{
    public async Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarUbicaciones consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT id, almacen, area_id, clave, descripcion, condicion, activo
            FROM almacen.ubicacion WHERE (@almacen IS NULL OR almacen = @almacen) ORDER BY clave
            """;
        await using var cmd = replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("almacen", NpgsqlDbType.Varchar, (object?)consulta.Almacen ?? DBNull.Value);
        await using var filas = await cmd.ExecuteReaderAsync(cancelacion);
        var resultado = new List<Ubicacion>();
        while (await filas.ReadAsync(cancelacion))
            resultado.Add(new Ubicacion(filas.GetGuid(0), filas.GetString(1), filas.IsDBNull(2) ? null : filas.GetGuid(2), filas.GetString(3), filas.IsDBNull(4) ? null : filas.GetString(4), filas.GetString(5), filas.GetBoolean(6)));
        return resultado;
    }
}
