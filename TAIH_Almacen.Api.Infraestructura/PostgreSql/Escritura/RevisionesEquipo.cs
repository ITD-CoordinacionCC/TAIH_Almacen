using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class RevisionesEquipo(NpgsqlDataSource principal) : IRevisionesEquipo
{
    public async Task<IReadOnlyList<EquipoPendienteRevision>> Listar(int desplazamiento,CancellationToken ct)
    {
        await using var q=principal.CreateCommand("""
            SELECT e.id,e.numero_inventario,a.clave,a.nombre,u.clave,e.estado_operativo,e.version,x.devuelto_en,x.condicion_devolucion
            FROM almacen.equipo_hospitalario e JOIN almacen.articulo a ON a.id=e.articulo_id
            LEFT JOIN almacen.ubicacion u ON u.id=e.ubicacion_id
            JOIN LATERAL (SELECT devuelto_en,condicion_devolucion FROM almacen.asignacion_equipo
                WHERE equipo_id=e.id AND devuelto_en IS NOT NULL ORDER BY devuelto_en DESC,id DESC LIMIT 1) x ON true
            WHERE e.bloqueado_revision AND e.estado_custodia='ALMACEN'
            AND NOT EXISTS(SELECT FROM almacen.asignacion_equipo WHERE equipo_id=e.id AND devuelto_en IS NULL)
            ORDER BY x.devuelto_en,e.id LIMIT 50 OFFSET @d
            """);
        q.Parameters.AddWithValue("d",desplazamiento);
        await using var r=await q.ExecuteReaderAsync(ct);
        var lista=new List<EquipoPendienteRevision>();
        while(await r.ReadAsync(ct))lista.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.IsDBNull(4)?null:r.GetString(4),r.GetString(5),r.GetInt32(6),r.GetFieldValue<DateTimeOffset>(7),r.IsDBNull(8)?null:r.GetString(8)));
        return lista;
    }
    public async Task<ResultadoRevisionEquipo> Registrar(Guid equipo,DictamenEquipo datos,Guid actor,CancellationToken ct)
    {
        await using var q=principal.CreateCommand("SELECT almacen.revisar_equipo_devuelto(@o,@e,@v,@d,@m,@a)");
        q.Parameters.AddWithValue("o",datos.OperacionId);q.Parameters.AddWithValue("e",equipo);
        q.Parameters.AddWithValue("v",datos.Version);q.Parameters.AddWithValue("d",datos.Decision);
        q.Parameters.AddWithValue("m",datos.Motivo);q.Parameters.AddWithValue("a",actor);
        try{return JsonSerializer.Deserialize<ResultadoRevisionEquipo>((string)(await q.ExecuteScalarAsync(ct))!,JsonSerializerOptions.Web)!;}
        catch(PostgresException ex) when(ex.SqlState=="P0001")
        {throw new PrestamoEquipoException(ex.MessageText,409);}
    }
}
