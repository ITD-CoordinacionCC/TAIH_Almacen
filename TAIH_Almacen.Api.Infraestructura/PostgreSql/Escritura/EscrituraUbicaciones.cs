using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraUbicaciones(NpgsqlDataSource principal) : IEscrituraUbicaciones
{
    public async Task<Guid?> Registrar(RegistrarUbicacion comando, CancellationToken cancelacion)
    {
        const string sql = """
            INSERT INTO almacen.ubicacion (almacen, area_id, clave, descripcion, condicion)
            VALUES (@almacen, @area, @clave, @descripcion, @condicion)
            ON CONFLICT (clave) DO NOTHING RETURNING id
            """;
        await using var cmd = principal.CreateCommand(sql);
        cmd.Parameters.AddWithValue("almacen", comando.Almacen);
        cmd.Parameters.AddWithValue("area", NpgsqlDbType.Uuid, (object?)comando.AreaId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("clave", comando.Clave);
        cmd.Parameters.AddWithValue("descripcion", NpgsqlDbType.Varchar, (object?)comando.Descripcion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("condicion", comando.Condicion);
        return (Guid?)await cmd.ExecuteScalarAsync(cancelacion);
    }
}
