using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using TAIH_Almacen.Api.Servicios;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public sealed class AccesoLocalTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("?perfil=supervisor", true)]
    public async Task SoloElPerfilSupervisorCumpleLaPoliticaDeMantenimiento(string query, bool autorizado)
    {
        using var servicios = new ServiceCollection().AddLogging().AddAuthorization(o =>
            o.AddPolicy("ResolverFallaPiso", p => p.RequireRole("ALM_SUPERVISOR_ALMACEN")
                .RequireClaim("modulo", "ALM").RequireClaim("permiso", "almacen.mantenimiento.resolver")))
            .BuildServiceProvider();
        var contexto = new DefaultHttpContext();
        contexto.Connection.RemoteIpAddress = IPAddress.Loopback;
        contexto.Request.QueryString = new QueryString(query);
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Seguridad:PermisosPorRol:ALM_SUPERVISOR_ALMACEN:0"] = "almacen.mantenimiento.resolver",
            ["Seguridad:PermisosPorRol:ALM_ALMACENISTA:0"] = "almacen.inventario.leer"
        }).Build();
        var emisor = new AccesoLocal();
        var resultado = await emisor.Crear(contexto, configuracion);
        var valor = Assert.IsAssignableFrom<IValueHttpResult>(resultado).Value;
        var token = JsonSerializer.SerializeToElement(valor).GetProperty("token").GetString();
        var identidad = new JwtSecurityTokenHandler().ValidateToken(token, emisor.Validacion, out _);
        var decision = await servicios.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(identidad, null, "ResolverFallaPiso");
        Assert.Equal(autorizado, decision.Succeeded);
        Assert.Equal("no-store", contexto.Response.Headers.CacheControl);
    }

    [Theory]
    [InlineData("192.0.2.1", "?perfil=supervisor", 403)]
    [InlineData("127.0.0.1", "?perfil=administrador", 400)]
    [InlineData("127.0.0.1", "?perfil=trabajo-social", 400)]
    public async Task RechazaEmisionRemotaYPerfilesDesconocidos(string ip, string query, int esperado)
    {
        using var servicios = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var contexto = new DefaultHttpContext();
        contexto.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        contexto.Request.QueryString = new QueryString(query);
        var resultado = await new AccesoLocal().Crear(contexto, new ConfigurationBuilder().Build());
        Assert.Equal(esperado, Assert.IsAssignableFrom<IStatusCodeHttpResult>(resultado).StatusCode);
    }

    [Fact]
    public async Task PerfilTemporalTrabajoSocialSoloCreaYConsultaEnSuArea()
    {
        var contexto = new DefaultHttpContext();
        contexto.Connection.RemoteIpAddress = IPAddress.Loopback;
        contexto.Request.QueryString = new QueryString("?perfil=trabajo-social");
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["AccesoLocal:TrabajoSocialTemporal"] = "true"
        }).Build();
        var emisor = new AccesoLocal();
        var resultado = await emisor.Crear(contexto, configuracion);
        var token = JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<IValueHttpResult>(resultado).Value)
            .GetProperty("token").GetString();
        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, emisor.Validacion, out _);
        Assert.Equal(new[] { "almacen.equipos.seguimiento", "almacen.equipos.solicitar" },
            principal.FindAll("permiso").Select(c => c.Value).Order().ToArray());
        Assert.True(principal.HasClaim("area_id", "00000000-0000-4000-8000-000000005110"));
        Assert.True(principal.HasClaim("modulo", "TS"));
        Assert.True(principal.HasClaim("sub", "55555555-5555-4555-8555-555555555555"));
        Assert.DoesNotContain(principal.FindAll("rol"), c => c.Value.StartsWith("ALM_"));
        Assert.Equal("no-store", contexto.Response.Headers.CacheControl);
    }
}
