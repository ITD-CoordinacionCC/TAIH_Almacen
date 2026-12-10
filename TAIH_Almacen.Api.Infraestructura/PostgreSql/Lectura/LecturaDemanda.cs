using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaDemanda(NpgsqlDataSource replica) : ILecturaDemanda
{
    public async Task<JsonElement?> Obtener(Guid corte,CancellationToken cancellationToken)
    {
        await using var cmd=replica.CreateCommand("SELECT to_jsonb(r) FROM almacen.reporte_grupos_demanda r WHERE id=@id");
        cmd.Parameters.AddWithValue("id",corte);
        return await cmd.ExecuteScalarAsync(cancellationToken) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }

    public async Task<IReadOnlyList<JsonElement>> Consultar(ConsultarCoberturaGrupos consulta,CancellationToken cancellationToken)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT to_jsonb(r) FROM almacen.reporte_grupos_demanda r WHERE vigente AND area_id=@servicio
                AND desde=@desde AND hasta=@hasta ORDER BY tipo_atencion_id
            """);
        cmd.Parameters.AddWithValue("servicio",consulta.Servicio);
        cmd.Parameters.AddWithValue("desde",consulta.Desde);
        cmd.Parameters.AddWithValue("hasta",consulta.Hasta);
        await using var filas=await cmd.ExecuteReaderAsync(cancellationToken);
        var resultado=new List<JsonElement>();
        while (await filas.ReadAsync(cancellationToken))
            resultado.Add(JsonSerializer.Deserialize<JsonElement>(filas.GetString(0)));
        return resultado;
    }
}
