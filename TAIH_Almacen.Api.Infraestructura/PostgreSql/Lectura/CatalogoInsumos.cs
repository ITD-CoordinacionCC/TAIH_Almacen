using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class CatalogoInsumos(NpgsqlDataSource replica) : ICatalogoInsumos
{
    public async Task<IReadOnlyList<InsumoCatalogo>> Buscar(string busqueda, CancellationToken ct)
    {
        await using var comando = replica.CreateCommand("""
            SELECT clave, nombre, unidad_medida FROM almacen.articulo
            WHERE activo AND tipo <> 'EQUIPO'
              AND (strpos(lower(clave), lower(@q)) > 0 OR strpos(lower(nombre), lower(@q)) > 0)
            ORDER BY clave LIMIT 50
            """);
        comando.Parameters.AddWithValue("q", busqueda);
        var insumos = new List<InsumoCatalogo>();
        await using var filas = await comando.ExecuteReaderAsync(ct);
        while (await filas.ReadAsync(ct))
            insumos.Add(new(filas.GetString(0), filas.GetString(1), filas.GetString(2)));
        return insumos;
    }
}