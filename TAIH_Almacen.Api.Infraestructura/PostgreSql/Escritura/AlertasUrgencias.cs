using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class AlertasUrgencias(NpgsqlDataSource principal,NpgsqlDataSource replica) : IAlertasUrgencias
{
    public async Task<IReadOnlyList<JsonElement>> Leer(CancellationToken cancellationToken)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('id',a.id,'moduloDestino','URG','rolDestino','URG_ENFERMERO',
                'articuloId',c.articulo_id,'clave',i.clave,'insumo',i.nombre,
                'disponibilidad',0,'fechaDeteccion',a.detectada_en)
            FROM almacen.aviso_urgencias a
            JOIN almacen.insumo_critico_urgencias c ON c.articulo_id=a.articulo_id
            JOIN almacen.articulo i ON i.id=a.articulo_id
            WHERE a.cerrada_en IS NULL AND a.acusada_en IS NULL
            ORDER BY a.detectada_en,a.id
            """);
        await using var filas=await cmd.ExecuteReaderAsync(cancellationToken);
        var lista=new List<JsonElement>();
        while(await filas.ReadAsync(cancellationToken))
            lista.Add(JsonSerializer.Deserialize<JsonElement>(filas.GetString(0)));
        return lista;
    }
    public async Task Acusar(Guid id,Guid personal,CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.acusar_aviso_urgencias(@id,@personal)");
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("personal",personal);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
    public async Task Evaluar(CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.evaluar_insumos_urgencias()");
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
