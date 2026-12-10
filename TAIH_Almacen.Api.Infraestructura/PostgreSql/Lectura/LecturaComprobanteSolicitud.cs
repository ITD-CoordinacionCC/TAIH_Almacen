using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;

public sealed class LecturaComprobanteSolicitud(NpgsqlDataSource replica) : ILecturaComprobanteSolicitud
{
    public async Task<JsonElement?> Consultar(DescargarComprobanteSolicitud consulta, CancellationToken ct)
    {
        await using var comando = replica.CreateCommand("""
            SELECT jsonb_build_object(
                'folioSolicitud', s.folio, 'folioSalida', x.folio, 'areaDestinoId', x.area_destino_id,
                'despachadoEn', x.salida_en, 'recibidoEn', x.recibido_en,
                'sustitucion', (
                    SELECT b.detalle FROM almacen.bitacora b
                    WHERE b.entidad = 'salida' AND b.entidad_id = x.id AND b.accion = 'SUSTITUCION_DESPACHADA'
                    ORDER BY b.id DESC LIMIT 1
                ),
                'empaques', COALESCE((
                    SELECT b.detalle -> 'Comprobante' -> 'Empaques'
                    FROM almacen.bitacora b WHERE b.entidad_id = x.id
                      AND b.entidad = 'salida' AND b.accion = 'DESPACHO_CONFIRMADO'
                    ORDER BY b.id DESC LIMIT 1
                ), '[]'::jsonb),
                'partidas', COALESCE((
                    SELECT jsonb_agg(jsonb_build_object(
                        'partidaSalidaId', d.id, 'clave', a.clave, 'lote', l.lote,
                        'numeroLote', l.lote, 'fechaCaducidad', l.caducidad,
                        'ubicacion', u.clave, 'cantidad', d.cantidad, 'cantidadSurtida', d.cantidad
                    ) ORDER BY a.clave, l.lote, u.clave, d.id)
                    FROM almacen.salida_detalle d
                    JOIN almacen.articulo a ON a.id = d.articulo_id
                    JOIN almacen.ubicacion u ON u.id = d.ubicacion_id
                    LEFT JOIN almacen.lote l ON l.id = d.lote_id
                    WHERE d.salida_id = x.id
                ), '[]'::jsonb)
            )::text
            FROM almacen.salida x
            JOIN almacen.requisicion_interna s ON s.id = x.requisicion_id
            WHERE s.folio = @folio AND x.folio = @salida AND x.tipo = 'SURTIMIENTO'
              AND (@area IS NULL OR s.area_solicitante_id = @area)
            """);
        comando.Parameters.AddWithValue("folio", consulta.Folio);
        comando.Parameters.AddWithValue("salida", consulta.FolioSalida);
        comando.Parameters.AddWithValue("area", NpgsqlDbType.Uuid, (object?)consulta.AreaAutorizada ?? DBNull.Value);
        return await comando.ExecuteScalarAsync(ct) is string json
            ? JsonSerializer.Deserialize<JsonElement>(json)
            : null;
    }
}