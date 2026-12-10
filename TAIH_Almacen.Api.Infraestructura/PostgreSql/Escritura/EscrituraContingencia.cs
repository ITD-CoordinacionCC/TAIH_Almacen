using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Contingencia;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraContingencia(NpgsqlDataSource principal) : IEscrituraContingencia
{
    public async Task<string> Capturar(CapturarContingencia captura, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.capturar_contingencia(@folio,@tipo,@fecha,@datos,@actor)");
        cmd.Parameters.AddWithValue("folio",captura.Folio);
        cmd.Parameters.AddWithValue("tipo",captura.Tipo);
        cmd.Parameters.AddWithValue("fecha",captura.FechaFisica.UtcDateTime);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(captura.Datos,JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("actor",captura.Actor);
        return (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<string> Conciliar(ConciliarContingencia conciliacion, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.conciliar_contingencia(@folio,@digital,@actor)");
        cmd.Parameters.AddWithValue("folio",conciliacion.Folio);
        cmd.Parameters.AddWithValue("digital",conciliacion.FolioDigital);
        cmd.Parameters.AddWithValue("actor",conciliacion.Actor);
        return (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
