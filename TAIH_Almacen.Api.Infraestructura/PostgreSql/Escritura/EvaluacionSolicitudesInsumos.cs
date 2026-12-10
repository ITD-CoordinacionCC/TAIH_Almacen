using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Domain.Politicas;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EvaluacionSolicitudesInsumos(NpgsqlDataSource principal) : IEvaluacionSolicitudesInsumos
{
    public async Task<ResultadoEvaluacionSolicitud> Evaluar(
        EvaluarSolicitudInsumos comando, CancellationToken cancelacion)
    {
        await using var conexion = await principal.OpenConnectionAsync(cancelacion);
        await using var transaccion = await conexion.BeginTransactionAsync(cancelacion);
        await using var buscar = new NpgsqlCommand("""
            SELECT folio, solicitado_por, estado
            FROM almacen.requisicion_interna WHERE id = @id FOR UPDATE
            """, conexion, transaccion);
        buscar.Parameters.AddWithValue("id", comando.SolicitudId);
        string folio;
        Guid solicitadoPor;
        string estado;
        await using (var filas = await buscar.ExecuteReaderAsync(cancelacion))
        {
            if (!await filas.ReadAsync(cancelacion))
                return new(EstadoEvaluacionSolicitud.NoEncontrada,
                    Observacion: "La solicitud no existe.");
            folio = filas.GetString(0);
            solicitadoPor = filas.GetGuid(1);
            estado = filas.GetString(2);
        }
        if (solicitadoPor == comando.ResueltoPor)
            return new(EstadoEvaluacionSolicitud.ConflictoDeFunciones,
                Observacion: "Quien solicitó no puede resolver su propia solicitud.");
        if (estado != "SOLICITADA")
            return new(EstadoEvaluacionSolicitud.EstadoNoPermiteEvaluar,
                Observacion: "Solo se puede evaluar una solicitud en estado SOLICITADA.");

        object detalleAuditoria;
        string nuevoEstado;
        string accion;
        if (comando.Decision == DecisionSolicitudInsumos.Aprobar)
        {
            var partidas = await LeerPartidas(conexion, transaccion, comando.SolicitudId, cancelacion);
            var decisiones = comando.Partidas!;
            if (partidas.Count != decisiones.Count || decisiones.Any(p => !partidas.ContainsKey(p.Clave)))
                return new(EstadoEvaluacionSolicitud.Invalida,
                    Observacion: "Debe evaluar exactamente las partidas solicitadas.");
            var observacion = PoliticaAutorizacionSolicitud.Validar(decisiones.Select(p =>
                new CantidadPartidaEvaluada(partidas[p.Clave].Solicitada, p.CantidadAutorizada, p.Motivo)).ToArray());
            if (observacion is not null)
                return new(EstadoEvaluacionSolicitud.Invalida,
                    Observacion: observacion);

            foreach (var partida in decisiones)
            {
                await using var actualizar = new NpgsqlCommand("""
                    UPDATE almacen.requisicion_detalle SET cantidad_autorizada = @cantidad
                    WHERE id = @id
                    """, conexion, transaccion);
                actualizar.Parameters.AddWithValue("cantidad", partida.CantidadAutorizada);
                actualizar.Parameters.AddWithValue("id", partidas[partida.Clave].Id);
                await actualizar.ExecuteNonQueryAsync(cancelacion);
            }
            nuevoEstado = "AUTORIZADA";
            accion = "SOLICITUD_AUTORIZADA";
            detalleAuditoria = new
            {
                motivoGeneral = comando.MotivoGeneral,
                partidas = decisiones.Select(p => new
                {
                    clave = p.Clave,
                    solicitada = partidas[p.Clave].Solicitada,
                    autorizada = p.CantidadAutorizada,
                    motivo = p.Motivo
                }).ToArray()
            };
        }
        else
        {
            // Hasta que exista el estado DEVUELTA, la devolución cierra el folio original.
            // El área puede enviar un borrador corregido con un folio nuevo.
            nuevoEstado = "RECHAZADA";
            accion = comando.Decision == DecisionSolicitudInsumos.Devolver
                ? "SOLICITUD_DEVUELTA" : "SOLICITUD_RECHAZADA";
            detalleAuditoria = new { motivo = comando.MotivoGeneral };
        }

        await using (var actualizar = new NpgsqlCommand("""
            UPDATE almacen.requisicion_interna
            SET estado = @estado, autorizado_por = @usuario, autorizado_en = now(),
                motivo_rechazo = @motivo
            WHERE id = @id
            """, conexion, transaccion))
        {
            actualizar.Parameters.AddWithValue("estado", nuevoEstado);
            actualizar.Parameters.AddWithValue("usuario", comando.ResueltoPor);
            actualizar.Parameters.AddWithValue("motivo", NpgsqlDbType.Text,
                nuevoEstado == "RECHAZADA" ? comando.MotivoGeneral! : DBNull.Value);
            actualizar.Parameters.AddWithValue("id", comando.SolicitudId);
            await actualizar.ExecuteNonQueryAsync(cancelacion);
        }
        await using (var bitacora = new NpgsqlCommand("""
            INSERT INTO almacen.bitacora (usuario_id, accion, entidad, entidad_id, detalle)
            VALUES (@usuario, @accion, 'REQUISICION', @id, @detalle)
            """, conexion, transaccion))
        {
            bitacora.Parameters.AddWithValue("usuario", comando.ResueltoPor);
            bitacora.Parameters.AddWithValue("accion", accion);
            bitacora.Parameters.AddWithValue("id", comando.SolicitudId);
            bitacora.Parameters.AddWithValue("detalle", NpgsqlDbType.Jsonb,
                JsonSerializer.Serialize(detalleAuditoria));
            await bitacora.ExecuteNonQueryAsync(cancelacion);
        }
        await transaccion.CommitAsync(cancelacion);
        return new(EstadoEvaluacionSolicitud.Aplicada, comando.SolicitudId, folio);
    }

    private static async Task<Dictionary<string, (Guid Id, decimal Solicitada)>> LeerPartidas(
        NpgsqlConnection conexion, NpgsqlTransaction transaccion, Guid solicitudId,
        CancellationToken cancelacion)
    {
        await using var buscar = new NpgsqlCommand("""
            SELECT d.id, a.clave, d.cantidad_solicitada
            FROM almacen.requisicion_detalle d
            JOIN almacen.articulo a ON a.id = d.articulo_id
            WHERE d.requisicion_id = @id FOR UPDATE OF d
            """, conexion, transaccion);
        buscar.Parameters.AddWithValue("id", solicitudId);
        var partidas = new Dictionary<string, (Guid, decimal)>(StringComparer.Ordinal);
        await using var filas = await buscar.ExecuteReaderAsync(cancelacion);
        while (await filas.ReadAsync(cancelacion))
            partidas.Add(filas.GetString(1), (filas.GetGuid(0), filas.GetDecimal(2)));
        return partidas;
    }
}
