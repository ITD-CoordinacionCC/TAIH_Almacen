using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraApertura(NpgsqlDataSource principal) : IEscrituraApertura
{
    public async Task<RevisionApertura> Importar(ImportarApertura solicitud, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("""
            SELECT id,folio,total_acta,errores,confirmado_en FROM almacen.revisar_apertura(@id,@folio,@corte,@total,@partidas,@usuario)
            """);
        cmd.Parameters.AddWithValue("id", solicitud.Id);
        cmd.Parameters.AddWithValue("folio", solicitud.Folio);
        cmd.Parameters.AddWithValue("corte", solicitud.Corte.ToUniversalTime());
        cmd.Parameters.AddWithValue("total", solicitud.TotalActa);
        cmd.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(solicitud.Partidas, JsonSerializerOptions.Web));
        cmd.Parameters.AddWithValue("usuario", solicitud.Usuario);
        return await Leer(cmd, cancellationToken);
    }

    public async Task<RevisionApertura> Confirmar(ConfirmarApertura solicitud, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("""
            SELECT id,folio,total_acta,errores,confirmado_en FROM almacen.confirmar_apertura(@id,@usuario)
            """);
        cmd.Parameters.AddWithValue("id", solicitud.Id);
        cmd.Parameters.AddWithValue("usuario", solicitud.Usuario);
        return await Leer(cmd, cancellationToken);
    }

    private static async Task<RevisionApertura> Leer(NpgsqlCommand cmd, CancellationToken cancellationToken)
    {
        await using var fila = await cmd.ExecuteReaderAsync(cancellationToken);
        await fila.ReadAsync(cancellationToken);
        return new(fila.GetGuid(0),fila.GetString(1),fila.GetDecimal(2),fila.GetFieldValue<string[]>(3),
            fila.IsDBNull(4) ? null : fila.GetFieldValue<DateTimeOffset>(4));
    }
}
