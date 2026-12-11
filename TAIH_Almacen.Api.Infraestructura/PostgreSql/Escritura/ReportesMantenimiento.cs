using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class ReportesMantenimiento(NpgsqlDataSource fuente) : IReportesMantenimiento
{
    public async Task<IReadOnlyList<FallaPisoAbierta>> ListarAbiertas(int desplazamiento, CancellationToken ct)
    {
        await using var comando = fuente.CreateCommand("""
            SELECT folio, creado_en, datos FROM almacen.reporte_mantenimiento
            WHERE estado='ABIERTO' ORDER BY creado_en, folio LIMIT 50 OFFSET @desplazamiento
            """);
        comando.Parameters.AddWithValue("desplazamiento", desplazamiento);
        await using var lector = await comando.ExecuteReaderAsync(ct);
        var reportes = new List<FallaPisoAbierta>();
        while (await lector.ReadAsync(ct))
            reportes.Add(new(lector.GetString(0), lector.GetDateTime(1),
                JsonSerializer.Deserialize<FallaPiso>(lector.GetString(2))!));
        return reportes;
    }

    public async Task<ResultadoReporte> Registrar(RegistrarFallaPiso peticion, CancellationToken ct)
    {
        var folio = $"MANT-{Guid.NewGuid():N}";
        await using var comando = fuente.CreateCommand("""
            INSERT INTO almacen.reporte_mantenimiento AS previo(folio, area_id, folio_referencia, datos)
            SELECT @folio, area_id, @referencia, @datos
            FROM almacen.area_ref WHERE area_id=@area AND modulo='HOS' AND activo
            ON CONFLICT (area_id, folio_referencia) DO UPDATE
            SET folio_referencia=previo.folio_referencia WHERE previo.datos=EXCLUDED.datos
            RETURNING folio, estado, equipo_disponible, resolucion
            """);
        comando.Parameters.AddWithValue("folio", folio);
        comando.Parameters.AddWithValue("referencia", peticion.Falla.FolioReferencia);
        comando.Parameters.AddWithValue("area", peticion.AreaId);
        comando.Parameters.AddWithValue("datos", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(peticion.Falla));
        await using var lector = await comando.ExecuteReaderAsync(ct);
        if (!await lector.ReadAsync(ct))
            return new(EstadoOperacionReporte.Conflicto);
        var reporte = Leer(lector);
        return new(reporte.Folio == folio ? EstadoOperacionReporte.Aplicada : EstadoOperacionReporte.Repetida, reporte);
    }

    public async Task<ReporteMantenimiento?> Consultar(ConsultarFallaPiso peticion, CancellationToken ct)
    {
        await using var comando = fuente.CreateCommand("""
            SELECT folio, estado, equipo_disponible, resolucion FROM almacen.reporte_mantenimiento
            WHERE folio=@folio AND area_id=@area
            """);
        comando.Parameters.AddWithValue("folio", peticion.Folio);
        comando.Parameters.AddWithValue("area", peticion.AreaId);
        await using var lector = await comando.ExecuteReaderAsync(ct);
        return await lector.ReadAsync(ct) ? Leer(lector) : null;
    }

    public async Task<ResultadoReporte> Resolver(ResolverFallaPiso peticion, CancellationToken ct)
    {
        await using var comando = fuente.CreateCommand("""
            UPDATE almacen.reporte_mantenimiento
            SET estado='CERRADO', equipo_disponible=@disponible, resolucion=@resolucion,
                cerrado_por=COALESCE(cerrado_por,@responsable), cerrado_en=COALESCE(cerrado_en,now())
            WHERE folio=@folio AND (estado='ABIERTO' OR
                (cerrado_por=@responsable AND equipo_disponible=@disponible AND resolucion=@resolucion))
            RETURNING folio, estado, equipo_disponible, resolucion
            """);
        comando.Parameters.AddWithValue("folio", peticion.Folio);
        comando.Parameters.AddWithValue("disponible", peticion.EquipoDisponible);
        comando.Parameters.AddWithValue("resolucion", peticion.Resolucion);
        comando.Parameters.AddWithValue("responsable", peticion.Responsable);
        await using (var lector = await comando.ExecuteReaderAsync(ct))
        {
            if (await lector.ReadAsync(ct))
                return new(EstadoOperacionReporte.Aplicada, Leer(lector));
        }
        await using var consulta = fuente.CreateCommand(
            "SELECT EXISTS(SELECT 1 FROM almacen.reporte_mantenimiento WHERE folio=@folio)");
        consulta.Parameters.AddWithValue("folio", peticion.Folio);
        return new(await consulta.ExecuteScalarAsync(ct) is true
            ? EstadoOperacionReporte.Conflicto : EstadoOperacionReporte.NoEncontrada);
    }

    private static ReporteMantenimiento Leer(NpgsqlDataReader lector) =>
        new(lector.GetString(0), lector.GetString(1),
            lector.IsDBNull(2) ? null : lector.GetBoolean(2),
            lector.IsDBNull(3) ? null : lector.GetString(3));
}
