using Npgsql;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

namespace TAIH_Almacen.Api.Servicios;

public sealed class PublicadorAlertas(IServiceProvider servicios, IConfiguration configuracion,
    ILogger<PublicadorAlertas> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuracion.GetConnectionString("AlmacenEscritura"))) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var alcance = servicios.CreateScope();
                var despacho = alcance.ServiceProvider.GetRequiredService<DespachoIntegraciones>();
                await despacho.EscalarAlertas(stoppingToken);
                if (await despacho.EntregarSiguienteAlerta(stoppingToken)) continue;
            }
            catch (NpgsqlException ex) { logger.LogWarning(ex, "No se pudo procesar la cola de alertas"); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
