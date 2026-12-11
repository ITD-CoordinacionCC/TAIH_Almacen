using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaUbicaciones(NpgsqlDataSource replica) : ILecturaUbicaciones, IAlternativasUbicacion
{
    private const string Columnas = """
        SELECT u.id,u.almacen,u.area_id,u.clave,u.descripcion,u.condicion,u.activo,u.zona_clave,u.capacidad_maxima,u.unidad_capacidad,
          CASE WHEN u.capacidad_maxima IS NOT NULL THEN almacen.ocupacion_ubicacion(u.id) END,
          CASE WHEN u.capacidad_maxima IS NOT NULL THEN u.capacidad_maxima-almacen.ocupacion_ubicacion(u.id) END
        FROM almacen.ubicacion u
        """;
    public async Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarAlternativasUbicacion consulta, CancellationToken ct)
    {
        await using var cmd = replica.CreateCommand(Columnas + """

            JOIN almacen.articulo a ON a.id=@articulo AND a.activo AND a.condicion_almacenamiento=u.condicion
            WHERE u.activo AND u.almacen=@almacen AND (@excluir IS NULL OR u.id<>@excluir)
              AND (u.unidad_capacidad IS NULL OR u.unidad_capacidad=a.unidad_medida)
              AND (u.capacidad_maxima IS NULL OR u.capacidad_maxima-almacen.ocupacion_ubicacion(u.id)>=@cantidad)
            ORDER BY u.zona_clave,u.clave
            """);
        cmd.Parameters.AddWithValue("articulo",consulta.ArticuloId);
        cmd.Parameters.AddWithValue("almacen",consulta.Almacen);
        cmd.Parameters.AddWithValue("excluir",NpgsqlDbType.Uuid,(object?)consulta.ExcluirId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("cantidad",consulta.Cantidad);
        return await Leer(cmd,ct);
    }
    public async Task<IReadOnlyList<Ubicacion>> Consultar(ConsultarUbicaciones consulta, CancellationToken cancelacion)
    {
        const string sql = Columnas + " WHERE (@almacen IS NULL OR u.almacen = @almacen) ORDER BY u.zona_clave,u.clave";
        await using var cmd = replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("almacen", NpgsqlDbType.Varchar, (object?)consulta.Almacen ?? DBNull.Value);
        return await Leer(cmd,cancelacion);
    }

    private static async Task<IReadOnlyList<Ubicacion>> Leer(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var filas = await cmd.ExecuteReaderAsync(ct);
        var resultado = new List<Ubicacion>();
        while (await filas.ReadAsync(ct))
            resultado.Add(new Ubicacion(filas.GetGuid(0), filas.GetString(1), filas.IsDBNull(2) ? null : filas.GetGuid(2), filas.GetString(3), filas.IsDBNull(4) ? null : filas.GetString(4), filas.GetString(5), filas.GetBoolean(6),
                filas.GetString(7),filas.IsDBNull(8)?null:filas.GetDecimal(8),filas.IsDBNull(9)?null:filas.GetString(9),filas.IsDBNull(10)?null:filas.GetDecimal(10),filas.IsDBNull(11)?null:filas.GetDecimal(11)));
        return resultado;
    }
}
