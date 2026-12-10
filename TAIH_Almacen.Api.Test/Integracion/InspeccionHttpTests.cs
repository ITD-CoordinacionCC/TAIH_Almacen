using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario;

using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;


public sealed class ConZonaDemoAttribute : FactAttribute
{
    public ConZonaDemoAttribute()
    {
        if (Environment.GetEnvironmentVariable("ALMACEN_TEST_CU09_ZONA") is null)
            Skip = "Requiere zona de prueba con perfil de 2 a 8 grados, lote y conexiones de escritura y lectura.";
    }
}

public sealed class InspeccionHttpTests
{
    [ConZonaDemo]
    public async Task InspeccionFueraDeRangoQuedaDisponibleEnReplica()
    {
        var zona = Guid.Parse(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU09_ZONA")!);
        var escritor = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        await using var replica = NpgsqlDataSource.Create(lector);
        await using var modo = replica.CreateCommand("SELECT pg_is_in_recovery()");
        Assert.True(await modo.ExecuteScalarAsync() is true);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string,string?>
                { ["ConnectionStrings:AlmacenEscritura"] = escritor, ["ConnectionStrings:AlmacenLectura"] = lector }));
            host.ConfigureServices(services => services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Prueba";
                options.DefaultChallengeScheme = "Prueba";
            }).AddScheme<AuthenticationSchemeOptions, IdentidadPrueba>("Prueba", _ => { }));
        });
        using var cliente = app.CreateClient();


        const string ruta = "/api/inspecciones-resguardo";
        var datos = new MedicionResguardo(zona,9,50,true,true,true,"Prueba HTTP",null);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Operador-Prueba","1");
        using var registro = await cliente.PostAsJsonAsync(ruta,datos);
        Assert.Equal(HttpStatusCode.Created,registro.StatusCode);
        Assert.NotNull(registro.Headers.Location);
        using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var lectura = await cliente.GetAsync(registro.Headers.Location,plazo.Token);
            if (lectura.StatusCode == HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            lectura.EnsureSuccessStatusCode();
            var respuesta = await lectura.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: plazo.Token);
            var registroLeido = respuesta.GetProperty("inspeccion");
            Assert.Equal(zona,registroLeido.GetProperty("ubicacion_id").GetGuid());
            Assert.Equal(IdentidadPrueba.Usuario,registroLeido.GetProperty("usuario_id").GetGuid());
            var incidencia = respuesta.GetProperty("incidencia");
            Assert.Equal("TEMPERATURA_FUERA_DE_RANGO",Assert.Single(incidencia.GetProperty("motivos").EnumerateArray()).GetString());
            Assert.Equal(TimeSpan.FromHours(1),incidencia.GetProperty("hasta").GetDateTimeOffset()-incidencia.GetProperty("desde").GetDateTimeOffset());
            Assert.NotEqual(Guid.Empty,Assert.Single(incidencia.GetProperty("productos").EnumerateArray()).GetProperty("loteId").GetGuid());
            break;
        }
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        internal static readonly Guid Usuario = Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Usuario.ToString()),
                new Claim("permiso", Request.Headers.ContainsKey("X-Operador-Prueba") ? "almacen.resguardo.inspeccionar" : "almacen.inventario.leer")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme.Name)));
        }
    }
}
