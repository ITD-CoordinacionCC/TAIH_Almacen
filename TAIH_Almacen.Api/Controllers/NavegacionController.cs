using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace TAIH_Almacen.Api.Controllers;

[ApiController]
[Authorize]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/navegacion")]
public sealed class NavegacionController(EndpointDataSource endpoints,
    IApiDescriptionGroupCollectionProvider catalogo, IAuthorizationPolicyProvider politicas,
    IAuthorizationService autorizacion) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Consultar()
    {
        Response.Headers.CacheControl = "no-store";
        var permitidas = new HashSet<string>();
        foreach (var endpoint in endpoints.Endpoints)
        {
            if (endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } accion)
                continue;
            var politica = await AuthorizationPolicy.CombineAsync(politicas,
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || politica is null ||
                (await autorizacion.AuthorizeAsync(User, HttpContext, politica)).Succeeded)
                permitidas.Add(accion.Id);
        }
        return Ok(catalogo.ApiDescriptionGroups.Items.SelectMany(g => g.Items)
            .Where(a => a.ActionDescriptor is ControllerActionDescriptor &&
                a.RelativePath?.StartsWith("api/", StringComparison.Ordinal) == true &&
                a.RelativePath != "api/solicitudes-equipo/capacidades" &&
                permitidas.Contains(a.ActionDescriptor.Id))
            .Select(a => new
            {
                proceso = ((ControllerActionDescriptor)a.ActionDescriptor).ControllerName,
                accion = ((ControllerActionDescriptor)a.ActionDescriptor).ActionName,
                metodo = a.HttpMethod, ruta = a.RelativePath
            }));
    }
}
