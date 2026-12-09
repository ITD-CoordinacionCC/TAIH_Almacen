using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class EscrituraEntregasPrevistas(NpgsqlDataSource principal) : IEscrituraEntregasPrevistas
{
    public async Task<ResultadoEntregaPrevista> Registrar(RegistrarEntregaPrevista entrada, CancellationToken cancelacion)
    {
        await using var conexion = await principal.OpenConnectionAsync(cancelacion);
        await using var tx = await conexion.BeginTransactionAsync(cancelacion);
        await using var insertar = new NpgsqlCommand("INSERT INTO almacen.entrega_prevista (referencia, proveedor_id, prevista_para) VALUES (@referencia, @proveedor, @fecha) ON CONFLICT (referencia) DO NOTHING RETURNING id", conexion, tx);
        insertar.Parameters.AddWithValue("referencia", entrada.Referencia);
        insertar.Parameters.AddWithValue("proveedor", NpgsqlDbType.Uuid, (object?)entrada.ProveedorId ?? DBNull.Value);
        insertar.Parameters.AddWithValue("fecha", new DateTimeOffset(entrada.PrevistaPara.UtcTicks - entrada.PrevistaPara.UtcTicks % 10, TimeSpan.Zero));
        var nuevoId = (Guid?)await insertar.ExecuteScalarAsync(cancelacion);
        if (nuevoId is Guid id)
        {
            foreach (var partida in entrada.Partidas)
            {
                await using var cmd = new NpgsqlCommand("INSERT INTO almacen.entrega_prevista_detalle (entrega_id, articulo_id, cantidad) VALUES (@id, @articulo, @cantidad)", conexion, tx);
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("articulo", partida.ArticuloId);
                cmd.Parameters.AddWithValue("cantidad", partida.Cantidad);
                await cmd.ExecuteNonQueryAsync(cancelacion);
            }
            await tx.CommitAsync(cancelacion);
            return new(id, true, false);
        }
        await using var existente = new NpgsqlCommand("SELECT id, proveedor_id, prevista_para FROM almacen.entrega_prevista WHERE referencia = @referencia", conexion, tx);
        existente.Parameters.AddWithValue("referencia", entrada.Referencia);
        Guid existenteId; bool igual;
        await using (var filas = await existente.ExecuteReaderAsync(cancelacion))
        {
            await filas.ReadAsync(cancelacion);
            existenteId = filas.GetGuid(0);
            igual = (filas.IsDBNull(1) ? (Guid?)null : filas.GetGuid(1)) == entrada.ProveedorId && filas.GetFieldValue<DateTimeOffset>(2).UtcTicks == entrada.PrevistaPara.UtcTicks - entrada.PrevistaPara.UtcTicks % 10;
        }
        await using var detalles = new NpgsqlCommand("SELECT articulo_id, cantidad FROM almacen.entrega_prevista_detalle WHERE entrega_id = @id", conexion, tx);
        detalles.Parameters.AddWithValue("id", existenteId);
        var partidas = new Dictionary<Guid, decimal>();
        await using (var filas = await detalles.ExecuteReaderAsync(cancelacion))
            while (await filas.ReadAsync(cancelacion)) partidas.Add(filas.GetGuid(0), filas.GetDecimal(1));
        igual = igual && partidas.Count == entrada.Partidas.Count && entrada.Partidas.All(p => partidas.TryGetValue(p.ArticuloId, out var cantidad) && cantidad == p.Cantidad);
        await tx.CommitAsync(cancelacion);
        return new(existenteId, false, !igual);
    }
}
