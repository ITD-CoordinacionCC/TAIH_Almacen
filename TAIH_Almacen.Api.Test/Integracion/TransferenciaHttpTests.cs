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

public sealed class ConTransferenciaV2Attribute : FactAttribute
{
    public ConTransferenciaV2Attribute()
    {
        if (Environment.GetEnvironmentVariable("ALMACEN_TEST_CU07") != "1" ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")))
            Skip = "Requiere una base de prueba con migraciones 003, 004 y 005.";
    }
}

public class TransferenciaHttpTests
{
    [ConTransferenciaV2]
    public async Task ReimportarTrasladoYConfirmarDosVecesAcreditaSoloLoAceptado()
    {
        var admin = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!;
        var escritor = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var t = Guid.NewGuid();
        var d = Guid.NewGuid();
        var u = Guid.NewGuid();
        var a = Guid.NewGuid();
        var folio = t.ToString("N")[..20];
        await using var db = NpgsqlDataSource.Create(admin);
        await using var preparar = db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
              SELECT @a,@folio,'Prueba CU-07',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@u,@folio,'CENTRAL');
            INSERT INTO almacen.transferencia(id,folio,origen,destino,estado,registrado_por)
              VALUES(@t,@folio,'EMISOR','CENTRAL','DESPACHADA',@actor);
            INSERT INTO almacen.transferencia_detalle(id,transferencia_id,articulo_id,cantidad_enviada)
              VALUES(@d,@t,@a,100);
            """);
        preparar.Parameters.AddWithValue("a", a);
        preparar.Parameters.AddWithValue("t", t);
        preparar.Parameters.AddWithValue("d", d);
        preparar.Parameters.AddWithValue("u", u);
        preparar.Parameters.AddWithValue("actor", IdentidadPrueba.Usuario);
        preparar.Parameters.AddWithValue("folio", folio);
        await preparar.ExecuteNonQueryAsync();

        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string,string?>
                { ["ConnectionStrings:AlmacenEscritura"] = escritor, ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR") }));
            host.ConfigureServices(services => services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Prueba";
                options.DefaultChallengeScheme = "Prueba";
            }).AddScheme<AuthenticationSchemeOptions, IdentidadPrueba>("Prueba", _ => { }));
        });
        using var cliente = app.CreateClient();
        var ruta = $"/api/recepciones/transferencias/{t}";
        var datos = new DatosTraslado(folio, [new(d, 95, u, "CORRECTA", false)]);
        var primera = await cliente.PostAsJsonAsync(ruta, datos);
        primera.EnsureSuccessStatusCode();
        var id = (await primera.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recepcionId").GetGuid();
        var repetida = await cliente.PostAsJsonAsync(ruta, datos);
        repetida.EnsureSuccessStatusCode();
        Assert.Equal(id, (await repetida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recepcionId").GetGuid());
        await using var obtener = db.CreateCommand("SELECT id FROM almacen.recepcion_detalle WHERE recepcion_id=@id AND cantidad_esperada=100 AND cantidad_recibida=95 AND cantidad_aceptada=0");
        obtener.Parameters.AddWithValue("id", id);
        var detalle = Assert.IsType<Guid>(await obtener.ExecuteScalarAsync());
        var documento = new RevisionOrigen(true,"TRASLADO-TEST",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            "Almacen emisor","EVIDENCIA-TEST","Faltante de cinco documentado",true);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/origen/revision",documento)).StatusCode);
        var validacion = new DatosValidacionRecepcion([new(detalle, 95, 0, 0, null, null)]);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync($"/api/recepciones/{id}/validacion", validacion)).StatusCode);
        var operacion = new DatosConfirmacionRecepcion(Guid.NewGuid());
        for (int intento = 0; intento < 2; intento++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync($"/api/recepciones/{id}/confirmacion", operacion)).StatusCode);
        await using var verificar = db.CreateCommand("""
            SELECT cantidad,(SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r)
            FROM almacen.existencia WHERE articulo_id=@a AND ubicacion_id=@u
            """);
        verificar.Parameters.AddWithValue("r", id);
        verificar.Parameters.AddWithValue("a", a);
        verificar.Parameters.AddWithValue("u", u);
        await using var fila = await verificar.ExecuteReaderAsync();
        Assert.True(await fila.ReadAsync());
        Assert.Equal(95m, fila.GetDecimal(0));
        Assert.Equal(1L, fila.GetInt64(1));
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        internal static readonly Guid Usuario = Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Usuario.ToString()),
                new Claim("permiso", "almacen.recepcion.gestionar"), new Claim("permiso", "almacen.recepcion.origenes.autorizar")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme.Name)));
        }
    }
}
