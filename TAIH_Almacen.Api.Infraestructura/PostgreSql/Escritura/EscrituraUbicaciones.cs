using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraUbicaciones(NpgsqlDataSource principal) : IEscrituraUbicaciones, IEstadoUbicacion, IConfiguracionUbicacion
{
    public async Task<bool> Configurar(ConfigurarUbicacion solicitud, CancellationToken ct)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.configurar_ubicacion(@id,@zona,@condicion,@capacidad,@unidad,@motivo,@usuario)");
        cmd.Parameters.AddWithValue("id", solicitud.Id);
        cmd.Parameters.AddWithValue("zona", solicitud.Zona);
        cmd.Parameters.AddWithValue("condicion", solicitud.Condicion);
        cmd.Parameters.AddWithValue("capacidad", NpgsqlDbType.Numeric, (object?)solicitud.CapacidadMaxima ?? DBNull.Value);
        cmd.Parameters.AddWithValue("unidad", NpgsqlDbType.Text, (object?)solicitud.UnidadCapacidad ?? DBNull.Value);
        cmd.Parameters.AddWithValue("motivo", solicitud.Motivo);
        cmd.Parameters.AddWithValue("usuario", solicitud.Usuario);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<EstadoUbicacion?> Cambiar(CambiarEstadoUbicacion comando, CancellationToken ct)
    {
        await using var cmd = principal.CreateCommand("SELECT * FROM almacen.cambiar_estado_ubicacion(@id,@activo,@motivo,@usuario)");
        cmd.Parameters.AddWithValue("id", comando.Id);
        cmd.Parameters.AddWithValue("activo", comando.Activo);
        cmd.Parameters.AddWithValue("motivo", comando.Motivo);
        cmd.Parameters.AddWithValue("usuario", comando.Usuario);
        await using var filas = await cmd.ExecuteReaderAsync(ct);
        return await filas.ReadAsync(ct) ? new(filas.GetGuid(0), filas.GetBoolean(1), filas.GetBoolean(2)) : null;
    }

    public async Task<Guid?> Registrar(RegistrarUbicacion comando, CancellationToken cancelacion)
    {
        const string sql = """
            INSERT INTO almacen.ubicacion (almacen, area_id, clave, descripcion, condicion,zona_clave,capacidad_maxima,unidad_capacidad)
            VALUES (@almacen, @area, @clave, @descripcion, @condicion,@zona,@capacidad,@unidad)
            ON CONFLICT (clave) DO NOTHING RETURNING id
            """;
        await using var cmd = principal.CreateCommand(sql);
        cmd.Parameters.AddWithValue("almacen", comando.Almacen);
        cmd.Parameters.AddWithValue("area", NpgsqlDbType.Uuid, (object?)comando.AreaId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("clave", comando.Clave);
        cmd.Parameters.AddWithValue("descripcion", NpgsqlDbType.Varchar, (object?)comando.Descripcion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("condicion", comando.Condicion);
        cmd.Parameters.AddWithValue("zona", comando.Zona);
        cmd.Parameters.AddWithValue("capacidad", NpgsqlDbType.Numeric, (object?)comando.CapacidadMaxima ?? DBNull.Value);
        cmd.Parameters.AddWithValue("unidad", NpgsqlDbType.Varchar, (object?)comando.UnidadCapacidad ?? DBNull.Value);
        return (Guid?)await cmd.ExecuteScalarAsync(cancelacion);
    }
}
