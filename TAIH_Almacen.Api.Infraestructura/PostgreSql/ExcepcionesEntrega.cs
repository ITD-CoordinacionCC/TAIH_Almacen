using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class ExcepcionesEntrega(NpgsqlDataSource principal,NpgsqlDataSource replica) : IExcepcionesEntrega
{
    public async Task<Guid> Registrar(RegistrarExcepcionEntrega solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.registrar_excepcion_entrega(@id,@referencia,@tipo,@motivo,@datos,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("referencia",solicitud.Referencia);
        cmd.Parameters.AddWithValue("tipo",solicitud.Tipo);
        cmd.Parameters.AddWithValue("motivo",solicitud.Motivo);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<Guid> Aclarar(AclararExcepcionEntrega solicitud,CancellationToken ct)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.aclarar_excepcion_entrega(@id,@datos,@actor)");
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        cmd.Parameters.AddWithValue("actor",solicitud.UsuarioId);
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(string referencia,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('referencia',@referencia,'entregaId',ep.id,'fechaPrevista',ep.prevista_para,
              'estado',CASE WHEN EXISTS(SELECT FROM almacen.excepcion_entrega ee WHERE ee.referencia=@referencia AND ee.estado='ABIERTA')
                THEN 'EN_EXCEPCION' ELSE coalesce(ep.estado::text,'ACLARADA') END,
              'excepciones',(SELECT coalesce(jsonb_agg(to_jsonb(ee) ORDER BY ee.registrada_en,ee.id),'[]')
                FROM almacen.excepcion_entrega ee WHERE ee.referencia=@referencia))::text
            FROM (SELECT 1) base LEFT JOIN almacen.entrega_prevista ep ON ep.referencia=@referencia
            WHERE ep.id IS NOT NULL OR EXISTS(SELECT FROM almacen.excepcion_entrega ee WHERE ee.referencia=@referencia)
            """);
        cmd.Parameters.AddWithValue("referencia",referencia);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
