using Microsoft.Extensions.DependencyInjection;

namespace TAIH_Almacen.Api.Presenters;

public static class DependencyContainer
{
    public static IServiceCollection AddPresenters(this IServiceCollection services)
    {
        return services.AddMediatR(options =>
            options.RegisterServicesFromAssembly(typeof(DependencyContainer).Assembly));
    }
}
