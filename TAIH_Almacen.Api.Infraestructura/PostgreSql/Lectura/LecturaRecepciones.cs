using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaRecepciones(NpgsqlDataSource replica) : ILecturaRecepciones
{
    public async Task<ValidacionRecepcion?> Consultar(ConsultarValidacionRecepcion consulta, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT r.id,r.folio,r.estado,r.validada_por,r.validada_en,c.recepcion_id IS NOT NULL,
                   d.id,d.articulo_id,d.cantidad_recibida,d.cantidad_aceptada,d.cantidad_rechazada,d.cantidad_retenida,
                   d.motivo_diferencia,d.disposicion_diferencia,d.requiere_aceptacion_tecnica,d.aceptacion_tecnica,
                   d.dictamen_observacion,d.dictamen_evidencia,d.dictamen_por,d.dictamen_en
            FROM almacen.recepcion r
            LEFT JOIN almacen.recepcion_confirmacion c ON c.recepcion_id=r.id
            LEFT JOIN almacen.recepcion_detalle d ON d.recepcion_id=r.id
            WHERE r.id=@id ORDER BY d.id
            """;
        await using var cmd=replica.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id",consulta.RecepcionId);
        await using var filas=await cmd.ExecuteReaderAsync(cancelacion);
        ValidacionRecepcion? recepcion=null;
        var partidas=new List<PartidaValidada>();
        while (await filas.ReadAsync(cancelacion))
        {
            recepcion ??= new(filas.GetGuid(0), filas.GetString(1), filas.GetString(2), filas.IsDBNull(3) ? null : filas.GetGuid(3),
                filas.IsDBNull(4) ? null : filas.GetFieldValue<DateTimeOffset>(4), filas.GetBoolean(5), partidas);
            if (!filas.IsDBNull(6)) partidas.Add(new(filas.GetGuid(6), filas.GetGuid(7), filas.GetDecimal(8), filas.GetDecimal(9),
                filas.IsDBNull(10) ? null : filas.GetDecimal(10), filas.IsDBNull(11) ? null : filas.GetDecimal(11),
                filas.IsDBNull(12) ? null : filas.GetString(12), filas.IsDBNull(13) ? null : filas.GetString(13), filas.GetBoolean(14), filas.GetString(15),
                filas.IsDBNull(16) ? null : filas.GetString(16), filas.IsDBNull(17) ? null : filas.GetString(17),
                filas.IsDBNull(18) ? null : filas.GetGuid(18), filas.IsDBNull(19) ? null : filas.GetFieldValue<DateTimeOffset>(19)));
        }
        return recepcion;
    }
}
