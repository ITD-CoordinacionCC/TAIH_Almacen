using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public sealed class ConsultaCatalogoInventarioTests
{
    [Theory]
    [InlineData("almacen.inventario.leer",HttpStatusCode.OK)]
    [InlineData("almacen.catalogo.leer",HttpStatusCode.OK)]
    [InlineData("almacen.solicitudes.crear",HttpStatusCode.OK)]
    [InlineData("almacen.equipos.seguimiento",HttpStatusCode.Forbidden)]
    public async Task BuscarNoRequierePermisoDeCrearYNoConcedeEscritura(string permiso,HttpStatusCode esperado)
    {
        using var app=new WebApplicationFactory<Program>().WithWebHostBuilder(h=>
        {
            h.ConfigureAppConfiguration((_,c)=>c.AddInMemoryCollection(new Dictionary<string,string?>
            { ["ConnectionStrings:AlmacenEscritura"]="",["ConnectionStrings:AlmacenLectura"]="" }));
            h.ConfigureServices(s=>
            {
                s.AddSingleton<ICatalogoInsumos,CatalogoPrueba>();
                s.AddAuthentication(o=>{o.DefaultAuthenticateScheme="ConsultaCatalogo";o.DefaultChallengeScheme="ConsultaCatalogo";})
                    .AddScheme<AuthenticationSchemeOptions,Identidad>("ConsultaCatalogo",_=>{});
            });
        });
        using var cliente=app.CreateClient();cliente.DefaultRequestHeaders.Add("X-Permiso",permiso);
        using var r=await cliente.GetAsync("/api/catalogo/insumos?q=gasa");Assert.Equal(esperado,r.StatusCode);
        if(esperado==HttpStatusCode.OK)
            Assert.Equal("GASA-PRUEBA",(await r.Content.ReadFromJsonAsync<InsumoCatalogo[]>())!.Single().Clave);
        if(permiso!="almacen.solicitudes.crear")
            Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync("/api/solicitudes-insumos",new{})).StatusCode);
    }
    public sealed class CatalogoPrueba : ICatalogoInsumos
    {
        public Task<IReadOnlyList<InsumoCatalogo>> Buscar(string busqueda,CancellationToken ct)
            =>Task.FromResult<IReadOnlyList<InsumoCatalogo>>([new("GASA-PRUEBA","Gasa de prueba","PZA")]);
    }
    public sealed class Identidad(IOptionsMonitor<AuthenticationSchemeOptions> o,ILoggerFactory l,UrlEncoder e)
        : AuthenticationHandler<AuthenticationSchemeOptions>(o,l,e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            =>Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("permiso",Request.Headers["X-Permiso"].ToString())],Scheme.Name)),Scheme.Name)));
    }
}
