using MediatR;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api;

public sealed class VigilanciaCaducidades(IServiceScopeFactory scopes, ILogger<VigilanciaCaducidades> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var reloj = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(new EvaluarCaducidades(), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex,"Fallo la evaluacion de caducidades. Revise la politica y la primaria.");
            }
        } while (await reloj.WaitForNextTickAsync(ct));
    }
}
