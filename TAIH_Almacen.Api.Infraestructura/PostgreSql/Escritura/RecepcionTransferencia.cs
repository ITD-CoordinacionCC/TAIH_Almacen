using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

// CU-25 conserva su contrato, pero CU-04/CU-07 son la unica fuente de entradas.
public sealed class RecepcionTransferencia(NpgsqlDataSource principal) : IRecepcionTransferencia
{
    public async Task<ResultadoRecepcionTransferencia?> Recibir(RecibirTransferencia recepcion,CancellationToken ct)
    {
        await using var cn=await principal.OpenConnectionAsync(ct);
        await using var tx=await cn.BeginTransactionAsync(ct);
        var recibidas=recepcion.Partidas.OrderBy(p=>p.ArticuloId).ThenBy(p=>p.LoteId).ToArray();
        NpgsqlCommand Crear(string sql)
        {
            var cmd=new NpgsqlCommand(sql,cn,tx);
            cmd.Parameters.AddWithValue("id",recepcion.TransferenciaId);
            return cmd;
        }
        string folio,estado,destino;
        await using(var cmd=Crear("SELECT folio,estado,destino FROM almacen.transferencia WHERE id=@id FOR UPDATE"))
        await using(var filas=await cmd.ExecuteReaderAsync(ct))
        {
            if(!await filas.ReadAsync(ct)) return null;
            folio=filas.GetString(0);estado=filas.GetString(1);destino=filas.GetString(2);
        }
        await using(var cmd=Crear("""
            SELECT detalle::text FROM almacen.bitacora
            WHERE entidad_id=@id AND entidad='transferencia' AND accion='TRANSFERENCIA_RECIBIDA'
            """))
        {
            if(await cmd.ExecuteScalarAsync(ct) is string json)
            {
                var anterior=JsonSerializer.Deserialize<RegistroRecepcion>(json);
                if (anterior is not null && anterior.Recibidas.SequenceEqual(recibidas) &&
                    (recepcion.Captura is null || anterior.Captura == JsonSerializer.Serialize(recepcion.Captura)))
                    return anterior.Resultado;
                throw new TransferenciaInvalidaException("La recepcion ya fue registrada con otros datos.");
            }
        }
        if(destino!="CENTRAL" || estado is not ("DESPACHADA" or "RECIBIDA" or "CONCILIADA"))
            throw new TransferenciaInvalidaException("La prueba actual recibe solo traslados despachados a CENTRAL.");
        Guid recibo;
        await using(var cmd=Crear("SELECT recepcion_id FROM almacen.importacion_transferencia WHERE transferencia_id=@id"))
        {
            var vinculada = await cmd.ExecuteScalarAsync(ct);
            if (recepcion.Captura is { } captura)
            {
                if (vinculada is Guid)
                    throw new TransferenciaInvalidaException("Ya hay una recepcion capturada. Completa el flujo por etapas.");
                recibo = await PrepararRecepcion(captura);
            }
            else
            {
                recibo = vinculada is Guid id ? id : throw new TransferenciaInvalidaException(
                    "Capture primero la recepcion mediante CU-07, revise el origen documental y clasifique las cantidades mediante CU-06.");
            }
        }
        var diferencias=new List<DiferenciaTransferencia>();
        await using(var cmd=Crear("""
            SELECT td.articulo_id,td.lote_id,td.cantidad_enviada,
              (SELECT sum(rd.cantidad_aceptada) FROM almacen.recepcion_detalle rd
               LEFT JOIN almacen.lote l ON l.id=td.lote_id
               WHERE rd.recepcion_id=@r AND rd.articulo_id=td.articulo_id
                 AND nullif(rd.lote,'') IS NOT DISTINCT FROM l.lote) AS aceptada
            FROM almacen.transferencia_detalle td WHERE td.transferencia_id=@id
            ORDER BY td.articulo_id,td.lote_id
            """))
        {
            cmd.Parameters.AddWithValue("r",recibo);
            await using var filas=await cmd.ExecuteReaderAsync(ct);
            var pendientes=recibidas.ToDictionary(p=>(p.ArticuloId,p.LoteId));
            while(await filas.ReadAsync(ct))
            {
                var articulo=filas.GetGuid(0);Guid? lote=filas.IsDBNull(1) ? null : filas.GetGuid(1);
                if(!pendientes.Remove((articulo,lote),out var partida) || filas.IsDBNull(3) ||
                    partida.CantidadAceptada!=filas.GetDecimal(3) || partida.CantidadAceptada>filas.GetDecimal(2))
                    throw new TransferenciaInvalidaException("Las cantidades deben coincidir con la validacion CU-06 de todas las partidas.");
                var faltante=filas.GetDecimal(2)-partida.CantidadAceptada;
                if(faltante>0 && string.IsNullOrWhiteSpace(partida.Observacion))
                    throw new TransferenciaInvalidaException("Registre una observacion por cada diferencia.");
                diferencias.Add(new(articulo,lote,filas.GetDecimal(2),partida.CantidadAceptada,faltante,partida.Observacion));
            }
            if(pendientes.Count!=0 || diferencias.Count==0) throw new TransferenciaInvalidaException("Revise las partidas del traslado.");
        }
        // Una confirmacion previa de CU-04 ya es el resultado definitivo: nunca acreditar otra entrada.
        await using(var cmd=Crear("""
            SELECT EXISTS(SELECT FROM almacen.recepcion_confirmacion WHERE recepcion_id=@r)
            """))
        {
            cmd.Parameters.AddWithValue("r",recibo);
            if(await cmd.ExecuteScalarAsync(ct) is not true)
            {
                await using var confirmar=Crear("SELECT almacen.confirmar_recepcion(@r,@id,@actor)");
                confirmar.Parameters.AddWithValue("r",recibo);
                confirmar.Parameters.AddWithValue("actor",recepcion.Operador);
                await confirmar.ExecuteScalarAsync(ct);
            }
        }
        estado=diferencias.Any(d=>d.Diferencia>0) ? "RECIBIDA" : "CONCILIADA";
        var resultado=new ResultadoRecepcionTransferencia(folio,estado,diferencias);
        await using(var cmd=Crear("""
            INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
            VALUES(@actor,'TRANSFERENCIA_RECIBIDA','transferencia',@id,@datos)
            """))
        {
            cmd.Parameters.AddWithValue("actor",recepcion.Operador);
            cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(new RegistroRecepcion(recibidas, resultado, recepcion.Captura is null ? null : JsonSerializer.Serialize(recepcion.Captura))));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return resultado;

        async Task<Guid> PrepararRecepcion(RecepcionCompletaTransferencia captura)
        {
            Guid idRecepcion;
            await using (var importar = Crear("SELECT almacen.importar_transferencia(@id,@folio,@actor,@partidas)"))
            {
                importar.Parameters.AddWithValue("folio", captura.FolioRecepcion);
                importar.Parameters.AddWithValue("actor", recepcion.Operador);
                importar.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb,
                    JsonSerializer.Serialize(captura.PartidasFisicas, JsonSerializerOptions.Web));
                idRecepcion = (Guid)(await importar.ExecuteScalarAsync(ct))!;
            }

            var validadas = new List<object>();
            var aceptadas = recibidas.ToDictionary(p => (p.ArticuloId, p.LoteId));
            await using (var buscar = Crear("""
                SELECT d.id,d.articulo_id,l.id,d.cantidad_recibida
                FROM almacen.recepcion_detalle d LEFT JOIN almacen.lote l
                  ON l.articulo_id=d.articulo_id AND l.lote=d.lote
                WHERE d.recepcion_id=@r
                """))
            {
                buscar.Parameters.AddWithValue("r", idRecepcion);
                await using var lector = await buscar.ExecuteReaderAsync(ct);
                while (await lector.ReadAsync(ct))
                {
                    var clave = (lector.GetGuid(1), lector.IsDBNull(2) ? (Guid?)null : lector.GetGuid(2));
                    if (!aceptadas.Remove(clave, out var partida) || partida.CantidadAceptada != lector.GetDecimal(3))
                        throw new TransferenciaInvalidaException("En la recepcion completa se acepta solo lo recibido e inspeccionado como conforme.");
                    validadas.Add(new { detalleId = lector.GetGuid(0), aceptada = partida.CantidadAceptada,
                        rechazada = 0, retenida = 0 });
                }
            }

            if (aceptadas.Count != 0 || validadas.Count == 0)
                throw new TransferenciaInvalidaException("Las partidas aceptadas no coinciden con la captura fisica.");

            await using (var validar = Crear("SELECT almacen.validar_recepcion(@r,@actor,@partidas)"))
            {
                validar.Parameters.AddWithValue("r", idRecepcion);
                validar.Parameters.AddWithValue("actor", recepcion.Operador);
                validar.Parameters.AddWithValue("partidas", NpgsqlDbType.Jsonb,
                    JsonSerializer.Serialize(validadas, JsonSerializerOptions.Web));
                await validar.ExecuteNonQueryAsync(ct);
            }

            await using var revisar = Crear("SELECT almacen.revisar_origen_recepcion(@r,@datos,@actor)");
            revisar.Parameters.AddWithValue("r", idRecepcion);
            revisar.Parameters.AddWithValue("actor", recepcion.Operador);
            revisar.Parameters.AddWithValue("datos", NpgsqlDbType.Jsonb, captura.Revision.GetRawText());
            await revisar.ExecuteNonQueryAsync(ct);
            return idRecepcion;
        }
    }
    private sealed record RegistroRecepcion(PartidaRecibidaTransferencia[] Recibidas,
        ResultadoRecepcionTransferencia Resultado, string? Captura = null);
}
