using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class ExcepcionesRotacion(NpgsqlDataSource principal) : IExcepcionesRotacion
{
    public async Task<Guid> Registrar(AprobarExcepcionRotacion datos,CancellationToken ct)
    {
        await using var conexion=await principal.OpenConnectionAsync(ct);
        await using var tx=await conexion.BeginTransactionAsync(ct);
        await using var cmd=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@operacion::text,0))",conexion,tx);
        cmd.Parameters.AddWithValue("operacion",datos.OperacionId);
        cmd.Parameters.AddWithValue("contenido",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(datos));
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.CommandText="SELECT detalle=@contenido::jsonb FROM almacen.bitacora WHERE entidad='ROTACION' AND entidad_id=@operacion AND accion='EXCEPCION_APROBADA'";
        var anterior=await cmd.ExecuteScalarAsync(ct);
        if(anterior is bool igual)
        {
            if(!igual) throw new InvalidOperationException("Operacion reutilizada con otros datos.");
            await tx.CommitAsync(ct);
            return datos.OperacionId;
        }
        cmd.CommandText="""
            SELECT d.id FROM almacen.requisicion_detalle d
            JOIN almacen.requisicion_interna r ON r.id=d.requisicion_id
            JOIN almacen.existencia e ON e.articulo_id=d.articulo_id AND e.id=@existencia
            JOIN almacen.ubicacion u ON u.id=e.ubicacion_id
            JOIN almacen.articulo a ON a.id=e.articulo_id
            LEFT JOIN almacen.lote l ON l.id=e.lote_id
            WHERE d.id=@detalle AND r.estado IN ('AUTORIZADA','EN_SURTIDO') AND a.activo AND u.activo AND u.almacen='CENTRAL'
              AND d.cantidad_autorizada-d.cantidad_surtida>=@cantidad
              AND ((NOT a.controla_caducidad AND l.caducidad IS NULL) OR l.caducidad>almacen.fecha_operativa()+@dias)
            FOR UPDATE OF d,r,e
            """;
        cmd.Parameters.AddWithValue("existencia",datos.ExistenciaId);
        cmd.Parameters.AddWithValue("detalle",datos.DetalleId);
        cmd.Parameters.AddWithValue("cantidad",datos.Cantidad);
        cmd.Parameters.AddWithValue("dias",datos.DiasMinimosDestino);
        if(await cmd.ExecuteScalarAsync(ct) is null) throw new InvalidOperationException("Partida o existencia no elegible.");
        cmd.CommandText="SELECT disponible>=@cantidad FROM almacen.v_existencia_disponible WHERE id=@existencia";
        if(await cmd.ExecuteScalarAsync(ct) is not true) throw new InvalidOperationException("Saldo disponible insuficiente.");
        cmd.CommandText="""
            INSERT INTO almacen.bitacora(usuario_id,accion,entidad,entidad_id,detalle)
            VALUES(@usuario,'EXCEPCION_APROBADA','ROTACION',@operacion,@contenido)
            """;
        cmd.Parameters.AddWithValue("usuario",datos.Responsable);
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return datos.OperacionId;
    }
}
