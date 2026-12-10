using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaArticuloCatalogo(NpgsqlDataSource replica) : ILecturaArticuloCatalogo
{
    public async Task<ArticuloCatalogo?> Consultar(string clave, CancellationToken ct)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT a.clave, a.nombre,
                CASE WHEN a.tipo = 'EQUIPO' THEN 'EQUIPO'
                     WHEN c.clave = 'INSTRUMENTAL' AND a.tipo = 'CONSUMIBLE' THEN 'INSTRUMENTAL'
                     ELSE 'INSUMO' END,
                CASE WHEN NOT a.activo THEN 0
                     WHEN a.tipo = 'EQUIPO' THEN (
                       SELECT count(*) FROM almacen.v_equipo_disponible eq
                       JOIN almacen.ubicacion u ON u.id = eq.ubicacion_id AND u.activo AND u.almacen = 'CENTRAL'
                       WHERE eq.articulo_id = a.id
                     )
                     ELSE COALESCE((
                       SELECT sum(e.disponible) FROM almacen.v_existencia_disponible e
                       JOIN almacen.ubicacion u ON u.id = e.ubicacion_id AND u.activo AND u.almacen = 'CENTRAL'
                       WHERE e.articulo_id = a.id
                     ), 0) END AS disponible,
                a.activo
            FROM almacen.articulo a JOIN almacen.categoria c ON c.id = a.categoria_id
            WHERE a.clave = @clave
            """);
        cmd.Parameters.AddWithValue("clave", clave);
        await using var filas = await cmd.ExecuteReaderAsync(ct);
        return await filas.ReadAsync(ct)
            ? new(filas.GetString(0), filas.GetString(1), filas.GetString(2), filas.GetDecimal(3), filas.GetBoolean(4))
            : null;
    }
}