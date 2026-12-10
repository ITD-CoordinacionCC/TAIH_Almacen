using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EvaluacionCaducidad(NpgsqlDataSource principal) : IEvaluacionCaducidad
{
    public async Task<int> Ejecutar(CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.evaluar_caducidades()");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
