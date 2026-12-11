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
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public sealed class NavegacionTests
{
    private static WebApplicationFactory<Program> Aplicacion() => new WebApplicationFactory<Program>()
        .WithWebHostBuilder(h =>
        {
            h.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = "", ["ConnectionStrings:AlmacenLectura"] = ""
            }));
            h.ConfigureServices(s => s.AddAuthentication(o =>
                { o.DefaultAuthenticateScheme = "Menu"; o.DefaultChallengeScheme = "Menu"; o.DefaultForbidScheme = "Menu"; })
                .AddScheme<AuthenticationSchemeOptions, Identidad>("Menu", _ => {}));
        });

    [Theory]
    [InlineData("lector", true, false, false, false)]
    [InlineData("almacenista", true, true, false, false)]
    [InlineData("supervisor", true, false, true, true)]
    [InlineData("permiso-sin-rol", false, false, false, false)]
    [InlineData("sin-modulo", false, false, false, false)]
    [InlineData("sin-permisos", false, false, false, false)]
    public async Task PublicaSoloLasOperacionesAutorizadasPorLasPoliticas(string perfil,
        bool inventario, bool despacho, bool autorizacion, bool mantenimiento)
    {
        using var app = Aplicacion(); using var cliente = app.CreateClient();
        cliente.DefaultRequestHeaders.Add("X-Perfil", perfil);
        using var r = await cliente.GetAsync("/api/navegacion");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl?.NoStore);
        var opciones = (await r.Content.ReadFromJsonAsync<Opcion[]>())!;
        Assert.Equal(inventario, opciones.Any(o => o.Proceso == "Inventario"));
        Assert.Equal(despacho, opciones.Any(o => o.Proceso == "SalidasSolicitudes"));
        Assert.Equal(autorizacion, opciones.Any(o => o.Proceso == "EvaluacionesSolicitudes"));
        Assert.Equal(mantenimiento, opciones.Any(o => o.Proceso == "ReportesMantenimiento" && o.Metodo == "GET" && o.Ruta == "api/reportes-mantenimiento"));
        Assert.DoesNotContain(opciones, o => o.Proceso == "Navegacion");
        if (!mantenimiento)
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/reportes-mantenimiento")).StatusCode);
    }

    [Fact]
    public async Task UnaSesionAusenteNoObtieneElMenu()
    {
        using var app = Aplicacion(); using var cliente = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync("/api/navegacion")).StatusCode);
    }

    public sealed record Opcion(string Proceso, string Accion, string Metodo, string Ruta);
    public sealed class Identidad(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e)
        : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var perfil = Request.Headers["X-Perfil"].ToString();
            if (perfil.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString()) };
            string[] permisos = perfil switch
            {
                "lector" => ["almacen.inventario.leer"],
                "almacenista" => ["almacen.inventario.leer", "almacen.solicitudes.despachar"],
                "supervisor" => ["almacen.inventario.leer", "almacen.solicitudes.autorizar", "almacen.mantenimiento.resolver"],
                "permiso-sin-rol" or "sin-modulo" => ["almacen.mantenimiento.resolver"],
                _ => []
            };
            claims.AddRange(permisos.Select(p => new Claim("permiso", p)));
            if (perfil is "supervisor" or "sin-modulo") claims.Add(new("rol", "ALM_SUPERVISOR_ALMACEN"));
            if (perfil != "sin-modulo") claims.Add(new("modulo", "ALM"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, "sub", "rol")), Scheme.Name)));
        }
    }
}
