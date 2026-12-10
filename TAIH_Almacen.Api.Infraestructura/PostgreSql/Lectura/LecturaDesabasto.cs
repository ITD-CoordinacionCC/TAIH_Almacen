using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaDesabasto(NpgsqlDataSource replica) : ILecturaDesabasto
{
    public async Task<IReadOnlyList<EvaluacionDesabasto>> Consultar(ConsultarDesabasto consulta, CancellationToken cancellationToken)
    {
        await using var cmd = replica.CreateCommand("""
            SELECT articulo_id,clave,unidad_medida,minimo,punto_reorden,maximo,libre,demanda_sin_reserva,
                   esperada,referencias,pendientes_autorizacion,consumo_reciente,consumo_previo,corte,bajo_reorden,cantidad_sugerida
              FROM almacen.evaluar_desabasto(@clave,@considerar)
             WHERE @clave IS NOT NULL OR bajo_reorden OR cardinality(pendientes_autorizacion)>0
             ORDER BY clave
            """);
        cmd.Parameters.AddWithValue("clave", NpgsqlDbType.Text, (object?)consulta.Clave ?? DBNull.Value);
        cmd.Parameters.AddWithValue("considerar", consulta.ConsiderarEntradas);
        var resultado = new List<EvaluacionDesabasto>();
        await using var fila = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await fila.ReadAsync(cancellationToken))
        {
            resultado.Add(new(fila.GetGuid(0), fila.GetString(1), fila.GetString(2), fila.GetDecimal(3),
                fila.GetDecimal(4), DecimalOpcional(fila, 5), fila.GetDecimal(6), fila.GetDecimal(7), fila.GetDecimal(8),
                fila.GetFieldValue<string[]>(9), fila.GetFieldValue<string[]>(10), DecimalOpcional(fila, 11),
                DecimalOpcional(fila, 12), fila.GetFieldValue<DateTimeOffset>(13), fila.GetBoolean(14),
                DecimalOpcional(fila, 15), consulta.ConsiderarEntradas));
        }
        return resultado;
    }

    private static decimal? DecimalOpcional(NpgsqlDataReader fila, int columna)
        => fila.IsDBNull(columna) ? null : fila.GetDecimal(columna);
}
