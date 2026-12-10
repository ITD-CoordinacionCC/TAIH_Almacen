using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql;

public sealed class TramitesCaducidad(NpgsqlDataSource principal, NpgsqlDataSource replica) : ITramitesCaducidad
{
    public async Task<JsonElement> ConsultarCandidatos(CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT coalesce(jsonb_agg(to_jsonb(c) ORDER BY c.caducidad,c.existencia_id),'[]')::text FROM (
                SELECT e.id existencia_id,e.articulo_id,e.lote_id,e.ubicacion_id,e.cantidad,e.disponible,
                       l.caducidad,CASE WHEN l.caducidad<=almacen.fecha_operativa() THEN 'CADUCADO' ELSE 'PROXIMO_CADUCAR' END situacion
                FROM almacen.v_existencia_disponible e JOIN almacen.ubicacion u ON u.id=e.ubicacion_id
                JOIN almacen.lote l ON l.id=e.lote_id CROSS JOIN almacen.politica_caducidad p
                WHERE u.almacen='CENTRAL' AND e.cantidad>0 AND l.caducidad<=almacen.fecha_operativa()+p.dias_aviso
            ) c
            """);
        var json=(string)(await cmd.ExecuteScalarAsync(ct))!;
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    public async Task<Guid> Ejecutar(GestionarTramiteCaducidad solicitud,CancellationToken ct)
    {
        var sql=solicitud.Accion switch
        {
            AccionTramite.Crear => """
                SELECT almacen.crear_tramite_caducidad(@id,@datos->>'tipo',(@datos->>'existenciaId')::uuid,
                  (@datos->>'cantidad')::numeric,@datos->>'destino',(@datos->>'proveedorId')::uuid,@datos->>'folioSalida',@actor)
                """,
            AccionTramite.Resolver => """
                SELECT almacen.resolver_tramite_caducidad(@id,(@datos->>'aprobar')::boolean,@datos->>'emisor',
                  (@datos->>'fecha')::date,@datos->>'referencia',@datos->>'evidencia',@actor)
                """,
            AccionTramite.Despachar => "SELECT almacen.despachar_tramite_caducidad(@id,@actor)",
            AccionTramite.Reponer => "SELECT almacen.reponer_canje(@id,(@datos->>'recepcionId')::uuid,(@datos->>'operacionId')::uuid,@actor)",
            AccionTramite.Acusar => "SELECT almacen.acusar_redistribucion(@id,(@datos->>'aceptada')::boolean,@datos->>'folio',@datos->>'evidencia',@actor)",
            _ => throw new ArgumentOutOfRangeException(nameof(solicitud))
        };
        await using var cmd=principal.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id",solicitud.Id);
        cmd.Parameters.AddWithValue("actor",solicitud.Responsable);
        cmd.Parameters.AddWithValue("datos",NpgsqlDbType.Jsonb,solicitud.Datos.GetRawText());
        return (Guid)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public async Task<JsonElement?> Consultar(Guid id,CancellationToken ct)
    {
        await using var cmd=replica.CreateCommand("""
            SELECT jsonb_build_object('tramite',to_jsonb(t),'salida',(SELECT to_jsonb(s) FROM almacen.salida s WHERE s.id=t.salida_id),
              'movimientosSalida',(SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m.id),'[]') FROM almacen.movimiento m
                 WHERE m.referencia_id=t.id AND m.referencia_tipo IN ('CANJE','REDISTRIBUCION')),
              'reposiciones',(SELECT coalesce(jsonb_agg(jsonb_build_object('vinculo',to_jsonb(rc),'movimientos',(
                  SELECT coalesce(jsonb_agg(to_jsonb(m) ORDER BY m.id),'[]') FROM almacen.movimiento m
                    WHERE m.referencia_id=rc.recepcion_id AND m.referencia_tipo='RECEPCION'))),'[]')
                 FROM almacen.reposicion_canje rc WHERE rc.tramite_id=t.id))::text
            FROM almacen.tramite_caducidad t WHERE t.id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<JsonElement>(json) : null;
    }
}
