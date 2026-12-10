using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraDemanda(NpgsqlDataSource principal) : IEscrituraDemanda
{
    public async Task<Guid> Importar(ImportarDemanda comando,CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.importar_demanda(@tipo,@desde,@hasta,@version,@datos,@actor)");
        cmd.Parameters.AddWithValue("tipo",comando.Tipo);
        cmd.Parameters.AddWithValue("desde",comando.Desde);
        cmd.Parameters.AddWithValue("hasta",comando.Hasta);
        cmd.Parameters.AddWithValue("version",comando.Version);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(comando.Datos,JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("actor",comando.Actor);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<Guid> Publicar(PublicarDemanda comando,CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.publicar_demanda(@id,@actor)");
        cmd.Parameters.AddWithValue("id",comando.Corte);
        cmd.Parameters.AddWithValue("actor",comando.Actor);
        return (Guid)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
