using System.Text.Json;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraReposicion(NpgsqlDataSource principal) : IEscrituraReposicion
{
    public async Task<ResultadoReposicion?> Proponer(ProponerReposicion propuesta, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.proponer_reposicion(@clave,@considerar,@usuario)::text");
        cmd.Parameters.AddWithValue("clave", propuesta.Clave);
        cmd.Parameters.AddWithValue("considerar", propuesta.ConsiderarEntradas);
        cmd.Parameters.AddWithValue("usuario", propuesta.Usuario);
        try
        {
            var json = (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
            return JsonSerializer.Deserialize<ResultadoReposicion>(json, JsonSerializerOptions.Web);
        }
        catch (PostgresException ex) when (ex.SqlState == "P0002") { return null; }
    }
}
