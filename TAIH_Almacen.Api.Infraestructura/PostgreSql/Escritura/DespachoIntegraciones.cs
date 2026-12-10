using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Integraciones;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class DespachoIntegraciones(NpgsqlDataSource principal,HttpClient canal,Func<string,Uri?> destino)
    : IReprocesoIntegraciones, IDisposable
{
    private sealed record Evento(Guid Id,string Grupo,Guid AgregadoId,string Tipo,short Version,Guid? Correlacion,JsonElement Datos);

    public async Task EscalarAlertas(CancellationToken cancellationToken)
    {
        await using var cmd=principal.CreateCommand("SELECT almacen.escalar_alertas()");
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> EntregarSiguienteAlerta(CancellationToken cancellationToken)
        => await Procesar(null,null,cancellationToken) is not null;

    public Task<ResultadoEntrega?> Reprocesar(ReprocesarEvento comando,CancellationToken cancellationToken)
        => Procesar(comando.Id,comando.Actor,cancellationToken);

    private async Task<ResultadoEntrega?> Procesar(Guid? id,Guid? actor,CancellationToken cancellationToken)
    {
        await using var conexion=await principal.OpenConnectionAsync(cancellationToken);
        await using var tx=await conexion.BeginTransactionAsync(cancellationToken);
        const string columnas = """
            SELECT id,agregado_tipo,agregado_id,tipo_evento,version_evento,correlation_id,payload,publicado_en,
                (SELECT acuse FROM almacen.intento_integracion i WHERE i.evento_id=o.id AND i.numero=o.intentos),omitido_en
            FROM almacen.outbox_evento o
            """;
        string seleccion=id.HasValue ? " WHERE id=@id FOR UPDATE" : """
             WHERE agregado_tipo='ALERTA_OPERATIVA' AND publicado_en IS NULL AND escalado_en IS NULL AND omitido_en IS NULL
                 AND (siguiente_intento IS NULL OR siguiente_intento<=now())
             ORDER BY ocurrido_en,id LIMIT 1 FOR UPDATE SKIP LOCKED
            """;
        await using var tomar=new NpgsqlCommand(columnas+" "+seleccion,conexion,tx);
        if (id.HasValue) tomar.Parameters.AddWithValue("id",id.Value);
        Evento evento;
        await using (var fila=await tomar.ExecuteReaderAsync(cancellationToken))
        {
            if (!await fila.ReadAsync(cancellationToken)) return null;
            if (!fila.IsDBNull(7)) return new("ENTREGADO",null,fila.IsDBNull(8) ? null : fila.GetString(8));
            if (!fila.IsDBNull(9)) return new("SUSTITUIDO","La evaluación de capacidad fue sustituida",null);
            evento=new(fila.GetGuid(0),fila.GetString(1),fila.GetGuid(2),fila.GetString(3),fila.GetInt16(4),
                fila.IsDBNull(5) ? null : fila.GetGuid(5),JsonSerializer.Deserialize<JsonElement>(fila.GetString(6)));
        }

        var resultado=await Enviar(evento,cancellationToken);
        await using var actualizar=new NpgsqlCommand("""
            WITH intento AS (
                UPDATE almacen.outbox_evento SET intentos=intentos+1,ultimo_error=coalesce(@error,ultimo_error),
                    publicado_en=CASE WHEN @estado='ENTREGADO' THEN clock_timestamp() END,
                    escalado_en=CASE WHEN @estado='ESCALADO' THEN clock_timestamp() END,
                    siguiente_intento=CASE WHEN @estado='ERROR' AND agregado_tipo='ALERTA_OPERATIVA'
                        THEN clock_timestamp()+interval '1 minute' END
                WHERE id=@id RETURNING id,intentos
            )
            INSERT INTO almacen.intento_integracion(evento_id,numero,solicitado_por,resultado,diagnostico,acuse)
                SELECT id,intentos,@actor,@estado,@error,@acuse FROM intento
            """,conexion,tx);
        actualizar.Parameters.AddWithValue("id",evento.Id);
        actualizar.Parameters.AddWithValue("actor",NpgsqlDbType.Uuid,(object?)actor ?? DBNull.Value);
        actualizar.Parameters.AddWithValue("estado",resultado.Estado);
        actualizar.Parameters.AddWithValue("error",NpgsqlDbType.Text,(object?)resultado.Diagnostico ?? DBNull.Value);
        actualizar.Parameters.AddWithValue("acuse",NpgsqlDbType.Text,(object?)resultado.Acuse ?? DBNull.Value);
        await actualizar.ExecuteNonQueryAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return resultado;
    }

    private async Task<ResultadoEntrega> Enviar(Evento evento,CancellationToken cancellationToken)
    {
        var uri=destino(evento.Grupo);
        if (uri is null) return new("ERROR","Canal sin configurar para "+evento.Grupo,null);
        bool alerta=evento.Grupo=="ALERTA_OPERATIVA";
        object cuerpo=alerta ? new { evento.Id, evento.Tipo, alerta=evento.Datos } :
            new { evento.Id, evento.Tipo, evento.Version, evento.AgregadoId, evento.Correlacion, datos=evento.Datos };
        try
        {
            using var solicitud=new HttpRequestMessage(HttpMethod.Post,uri) { Content=JsonContent.Create(cuerpo) };
            solicitud.Headers.Add("Idempotency-Key",evento.Id.ToString());
            using var respuesta=await canal.SendAsync(solicitud,cancellationToken);
            int codigo=(int)respuesta.StatusCode;
            if (!respuesta.IsSuccessStatusCode)
                return new(codigo is 400 or 409 or 422 ? "ESCALADO" : "ERROR",$"HTTP {codigo}",null);
            if (alerta) return new("ENTREGADO",null,$"HTTP {codigo}");
            var acuse=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (acuse.ValueKind==JsonValueKind.Object && acuse.TryGetProperty("eventoId",out var clave)
                && clave.ValueKind==JsonValueKind.String && clave.TryGetGuid(out var recibido) && recibido==evento.Id)
                return new("ENTREGADO",null,recibido.ToString());
            return new("ERROR","El acuse no corresponde al evento enviado",null);
        }
        catch (JsonException) { return new("ERROR","Acuse ausente o ilegible",null); }
        catch (HttpRequestException ex) { return new("ERROR",ex.HttpRequestError.ToString(),null); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new("ERROR","Tiempo de espera agotado",null); }
    }

    public void Dispose() => canal.Dispose();
}
