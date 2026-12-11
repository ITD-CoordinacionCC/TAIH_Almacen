using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;

namespace TAIH_Almacen.Api.Servicios;

public sealed class EvaluadorInsumosUrgencias(IServiceProvider servicios,IConfiguration configuracion,
    ILogger<EvaluadorInsumosUrgencias> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(string.IsNullOrWhiteSpace(configuracion.GetConnectionString("AlmacenEscritura"))) return;
        using var reloj=new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var alcance=servicios.CreateScope();
                await alcance.ServiceProvider.GetRequiredService<IAlertasUrgencias>().Evaluar(stoppingToken);
            }
            catch(NpgsqlException ex){logger.LogWarning(ex,"No se pudo evaluar el agotamiento para Urgencias");}
        } while(await reloj.WaitForNextTickAsync(stoppingToken));
    }
}
