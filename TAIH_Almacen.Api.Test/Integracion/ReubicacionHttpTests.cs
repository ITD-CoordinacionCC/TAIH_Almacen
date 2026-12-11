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
using TAIH_Almacen.Api.Controllers;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConReubicacionV2Attribute : FactAttribute
{
    public ConReubicacionV2Attribute()
    {
        if (Environment.GetEnvironmentVariable("ALMACEN_TEST_CU08") != "1" ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")))
            Skip = "Requiere una base de prueba con migraciones 006.";
    }
}


public class ReubicacionHttpTests
{
    [ConReubicacionV2]
    public async Task ReubicaSoloConPermisoYConservaSaldoYLoteAlReintentar()
    {
        var escritor = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var articulo = Guid.NewGuid();
        var lote = Guid.NewGuid();
        var origen = Guid.NewGuid();
        var destino = Guid.NewGuid();
        var existencia = Guid.NewGuid();
        await using var preparar = db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
              SELECT @a,left(@a::text,20),'Prueba CU-08',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(@l,@a,'L1');
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@u,left(@u::text,20),'CENTRAL'),(@v,left(@v::text,20),'CENTRAL');
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e,@a,@l,@u,100);
            """);
        preparar.Parameters.AddWithValue("a", articulo);
        preparar.Parameters.AddWithValue("l", lote);
        preparar.Parameters.AddWithValue("u", origen);
        preparar.Parameters.AddWithValue("v", destino);
        preparar.Parameters.AddWithValue("e", existencia);
        await preparar.ExecuteNonQueryAsync();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string,string?>
                {
                    ["ConnectionStrings:AlmacenEscritura"] = escritor,
                    ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
                }));
            host.ConfigureServices(services => services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Prueba";
                options.DefaultChallengeScheme = "Prueba";
            }).AddScheme<AuthenticationSchemeOptions, IdentidadPrueba>("Prueba", _ => { }));
        });
        using var cliente = app.CreateClient();

        var datos = new DatosReubicacion(Guid.NewGuid(), existencia, destino, 30m);
        const string ruta = "/api/reubicaciones";
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsJsonAsync(ruta, datos)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Operador-Prueba","1");
        for (var intento = 0; intento < 2; intento++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync(ruta, datos)).StatusCode);
        await using var verificar = db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e AND lote_id=@l),
                   (SELECT cantidad FROM almacen.existencia WHERE ubicacion_id=@v AND lote_id=@l),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@op AND lote_id=@l)
            """);
        verificar.Parameters.AddWithValue("e", existencia);
        verificar.Parameters.AddWithValue("l", lote);
        verificar.Parameters.AddWithValue("v", destino);
        verificar.Parameters.AddWithValue("op", datos.OperacionId);
        await using var fila = await verificar.ExecuteReaderAsync();
        Assert.True(await fila.ReadAsync());
        Assert.Equal(70m, fila.GetDecimal(0));
        Assert.Equal(30m, fila.GetDecimal(1));
        Assert.Equal(2L, fila.GetInt64(2));
    }
    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        internal static readonly Guid Usuario = Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Usuario.ToString()),
                new Claim("permiso", Request.Headers.ContainsKey("X-Operador-Prueba") ? "almacen.inventario.reubicar" : "almacen.inventario.leer")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme.Name)));
        }
    }
}
