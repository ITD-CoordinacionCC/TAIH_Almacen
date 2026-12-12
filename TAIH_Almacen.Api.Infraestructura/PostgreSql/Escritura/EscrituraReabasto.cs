using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraReabasto(NpgsqlDataSource principal) : IEscrituraReabasto
{
    public async Task<string> Enviar(EnviarMateriales solicitud, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.enviar_reabasto_materiales(@op,@usuario,@escenario,@pedido)");
        cmd.Parameters.AddWithValue("op", solicitud.Operacion);
        cmd.Parameters.AddWithValue("usuario", solicitud.Usuario);
        cmd.Parameters.AddWithValue("escenario", solicitud.Escenario);
        cmd.Parameters.AddWithValue("pedido", NpgsqlDbType.Jsonb, System.Text.Json.JsonSerializer.Serialize(
            solicitud.Partidas, System.Text.Json.JsonSerializerOptions.Web));
        return (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<string> Solicitar(SolicitarReabasto solicitud, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("SELECT almacen.solicitar_reabasto(@propuesta,@canal,@limite,@usuario)");
        cmd.Parameters.AddWithValue("propuesta", solicitud.PropuestaId);
        cmd.Parameters.AddWithValue("canal", solicitud.Canal);
        cmd.Parameters.AddWithValue("limite", solicitud.LimiteRespuesta.ToUniversalTime());
        cmd.Parameters.AddWithValue("usuario", solicitud.Usuario);
        return (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<string> Responder(RegistrarRespuestaReabasto respuesta, CancellationToken cancellationToken)
    {
        await using var cmd = principal.CreateCommand("""
            SELECT almacen.responder_reabasto(@folio,@operacion,@tipo,@referencia,@cantidad,@motivo,@usuario)
            """);
        cmd.Parameters.AddWithValue("folio", respuesta.Folio);
        cmd.Parameters.AddWithValue("operacion", respuesta.Operacion);
        cmd.Parameters.AddWithValue("tipo", respuesta.Tipo);
        cmd.Parameters.AddWithValue("referencia", NpgsqlDbType.Text, (object?)respuesta.Referencia ?? DBNull.Value);
        cmd.Parameters.AddWithValue("cantidad", NpgsqlDbType.Numeric, (object?)respuesta.CantidadConfirmada ?? DBNull.Value);
        cmd.Parameters.AddWithValue("motivo", NpgsqlDbType.Text, (object?)respuesta.Motivo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("usuario", respuesta.Usuario);
        return (string)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }
}
