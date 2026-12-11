using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaSeguimientoSolicitud(NpgsqlDataSource replica) : ILecturaSeguimientoSolicitud
{
    public async Task<JsonElement?> Consultar(ConsultarSeguimientoSolicitud consulta, CancellationToken ct)
    {
        await using var comando = replica.CreateCommand("""
            SELECT jsonb_build_object(
                'solicitudId',s.id,'area',coalesce(ar.nombre,s.modulo_origen),'moduloOrigen',s.modulo_origen,
                'prioridad',s.prioridad,'solicitadoEn',s.solicitado_en,
                'folio', s.folio, 'estado', s.estado,
                'requeridaPara', s.requerida_para, 'observacion', s.motivo_rechazo,
                'partidas', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object(
                        'clave', a.clave, 'nombre',a.nombre,'unidadBase',a.unidad_medida,'solicitada', d.cantidad_solicitada,
                        'clavePresentacion', d.clave_presentacion_solicitada,
                        'empaquesSolicitados', d.empaques_solicitados,
                        'unidadesPorEmpaque', d.unidades_por_empaque_solicitado,
                        'aprobada', d.cantidad_autorizada, 'despachada', d.cantidad_surtida,
                        'entregada', COALESCE((
                            SELECT SUM(CASE WHEN ps.id IS NULL THEN COALESCE(ac.aceptada, sd.cantidad)
                                ELSE round(COALESCE(ac.aceptada, sd.cantidad) *
                                    ps.cantidad_original_equivalente / ps.cantidad_base_sustituta, 2) END)
                            FROM almacen.salida sx
                            JOIN almacen.salida_detalle sd ON sd.salida_id = sx.id
                            LEFT JOIN almacen.propuesta_sustitucion ps ON ps.salida_id = sx.id
                            LEFT JOIN LATERAL (
                                SELECT (linea ->> 'Aceptada')::numeric AS aceptada
                                FROM almacen.bitacora b
                                CROSS JOIN LATERAL jsonb_array_elements(b.detalle -> 'Partidas') linea
                                WHERE b.entidad = 'salida' AND b.entidad_id = sx.id
                                  AND b.accion = 'ACUSE_SALIDA'
                                  AND linea ->> 'PartidaSalidaId' = sd.id::text
                                ORDER BY b.id DESC LIMIT 1
                            ) ac ON true
                            WHERE sx.requisicion_id = s.id AND sx.tipo = 'SURTIMIENTO'
                              AND sx.recibido_en IS NOT NULL
                              AND ((ps.id IS NULL AND sd.articulo_id = d.articulo_id) OR ps.partida_id = d.id)
                        ), 0),
                        'cancelada', CASE WHEN s.estado = 'CANCELADA'
                            THEN GREATEST(COALESCE(d.cantidad_autorizada, 0) - d.cantidad_surtida, 0)
                            ELSE d.cantidad_cerrada END,
                        'pendiente', CASE WHEN s.estado IN ('CANCELADA', 'RECHAZADA') THEN 0
                            ELSE GREATEST(COALESCE(d.cantidad_autorizada, 0) - d.cantidad_surtida - d.cantidad_cerrada, 0) END
                    ) ORDER BY a.clave)
                    FROM almacen.requisicion_detalle d
                    JOIN almacen.articulo a ON a.id = d.articulo_id
                    WHERE d.requisicion_id = s.id
                ), '[]'::jsonb),
                'comprobantes', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object(
                        'folio', x.folio, 'despachadoEn', x.salida_en, 'recibidoEn', x.recibido_en
                    ) ORDER BY x.salida_en, x.id)
                    FROM almacen.salida x WHERE x.requisicion_id = s.id AND x.tipo = 'SURTIMIENTO'
                ), '[]'::jsonb)
            )::text
            FROM almacen.requisicion_interna s
            LEFT JOIN almacen.area_ref ar ON ar.area_id=s.area_solicitante_id
            WHERE s.folio = @folio AND (@area IS NULL OR s.area_solicitante_id = @area)
            """);
        comando.Parameters.AddWithValue("folio", consulta.Folio);
        comando.Parameters.AddWithValue("area", NpgsqlDbType.Uuid, (object?)consulta.AreaAutorizada ?? DBNull.Value);
        return await comando.ExecuteScalarAsync(ct) is string json
            ? JsonSerializer.Deserialize<JsonElement>(json)
            : null;
    }
}
