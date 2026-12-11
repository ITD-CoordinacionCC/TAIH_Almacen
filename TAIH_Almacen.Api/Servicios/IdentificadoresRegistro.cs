using Microsoft.AspNetCore.Mvc.Filters;
using Npgsql;
using TAIH_Almacen.Api.Controllers;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;

namespace TAIH_Almacen.Api.Servicios;

// Las altas admiten omitir Id. Los clientes existentes pueden conservarlo para reintentos.
public sealed class IdentificadoresRegistro(IServiceProvider servicios)
    : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var nombre in context.ActionArguments.Keys.ToArray())
        {
            var valor = context.ActionArguments[nombre];
            var pendiente = valor switch
            {
                DatosExcepcionEntrega d => d.Id == Guid.Empty,
                DatosRecepcionOrigen d => d.Id == Guid.Empty,
                PlanInventarioFisico d => d.Id == Guid.Empty,
                DatosCapturaFisica d => d.Id == Guid.Empty,
                OrdenReconteo d => d.Id == Guid.Empty,
                DatosTramiteCaducidad d => d.Id == Guid.Empty,
                _ => false
            };
            if (!pendiente) continue;
            var principal = servicios.GetRequiredKeyedService<NpgsqlDataSource>("principal");
            await using var cmd = principal.CreateCommand("SELECT gen_random_uuid()");
            var id = (Guid)(await cmd.ExecuteScalarAsync(context.HttpContext.RequestAborted))!;
            context.ActionArguments[nombre] = valor switch
            {
                DatosExcepcionEntrega d => d with { Id = id },
                DatosRecepcionOrigen d => d with { Id = id },
                PlanInventarioFisico d => d with { Id = id },
                DatosCapturaFisica d => d with { Id = id },
                OrdenReconteo d => d with { Id = id },
                DatosTramiteCaducidad d => d with { Id = id },
                _ => valor
            };
        }
        await next();
    }
}
