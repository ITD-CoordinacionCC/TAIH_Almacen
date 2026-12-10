using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

[CollectionDefinition("Canal de alertas", DisableParallelization = true)]
public sealed class ColeccionAlertas { }

[Collection("Canal de alertas")]
public sealed class AlertasOperativasTests
{
    private sealed class CanalPrueba : HttpMessageHandler
    {
        public bool Disponible { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(Disponible ? HttpStatusCode.NoContent : HttpStatusCode.ServiceUnavailable));
    }

    [ConReplica]
    public async Task IncidenciaDuplicadaConservaUnaAlertaEscalaYReintentaHastaEntregar()
    {
        var responsable = Guid.NewGuid();
        string clave = responsable.ToString();
        var firma = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var canal = new CanalPrueba();
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["Alertas:Webhook"] = "https://canal.invalid/alertas"
            }));
            host.ConfigureServices(s =>
            {
                s.AddHttpClient("AvisosAlmacen").ConfigurePrimaryHttpMessageHandler(() => canal);
                s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>("Bearer",
                    o => o.TokenValidationParameters = new TokenValidationParameters
                    { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = firma });
            });
        });
        using var api = fabrica.CreateClient();
        var incidencia = new { tipo="INTEGRACION", claveEvento=clave, ambito="Compras", responsable, escalarEn=DateTimeOffset.UtcNow };
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await api.PostAsJsonAsync("/api/alertas", incidencia)).StatusCode);
            Identificar(responsable);
            var publicaciones = await Task.WhenAll(api.PostAsJsonAsync("/api/alertas",incidencia), api.PostAsJsonAsync("/api/alertas",incidencia));
            var ids = await Task.WhenAll(publicaciones.Select(async p =>
                (await p.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid()));
            var id = Assert.Single(ids.Distinct());
            string ruta = $"/api/alertas/{id}";
            var pendiente = await Esperar(id, a => a.GetProperty("avisos").GetArrayLength()==2 &&
                a.GetProperty("avisos").EnumerateArray().All(x => x.GetProperty("ultimoError").GetString()=="HTTP 503"));
            Assert.Equal(responsable,pendiente.GetProperty("responsable").GetGuid());
            Assert.NotEqual(JsonValueKind.Null,pendiente.GetProperty("escalada_en").ValueKind);
            Identificar(Guid.NewGuid());
            Assert.Equal(HttpStatusCode.Forbidden,(await api.PutAsync(ruta+"/acuse",null)).StatusCode);
            Identificar(responsable);
            var cierre = new { resolucion="Conexión restablecida" };
            Assert.Equal(HttpStatusCode.Conflict,(await api.PutAsJsonAsync(ruta+"/resolucion",cierre)).StatusCode);
            canal.Disponible = true;
            // Adelantar sólo el reloj del reintento de esta alerta.
            await using var adelantar = db.CreateCommand("UPDATE almacen.outbox_evento SET siguiente_intento=now() WHERE agregado_id=@id");
            adelantar.Parameters.AddWithValue("id",id);
            await adelantar.ExecuteNonQueryAsync();
            await Esperar(id,a => a.GetProperty("avisos").EnumerateArray().All(x => x.GetProperty("publicadoEn").ValueKind==JsonValueKind.String));
            (await api.PutAsync(ruta+"/acuse",null)).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(ruta+"/resolucion",cierre)).EnsureSuccessStatusCode();
            (await api.PutAsJsonAsync(ruta+"/resolucion",cierre)).EnsureSuccessStatusCode();
            await Esperar(id,a => a.GetProperty("resolucion").GetString()==cierre.resolucion);
            var nueva = await (await api.PostAsJsonAsync("/api/alertas",incidencia)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
            Assert.NotEqual(id,nueva.GetProperty("id").GetGuid());
        }
        finally
        {
            await using var limpiar = db.CreateCommand("""
                DELETE FROM almacen.outbox_evento WHERE agregado_tipo='ALERTA_OPERATIVA' AND agregado_id IN
                    (SELECT id FROM almacen.alerta_operativa WHERE clave_evento=@clave);
                DELETE FROM almacen.alerta_operativa WHERE clave_evento=@clave;
                """);
            limpiar.Parameters.AddWithValue("clave",clave);
            await limpiar.ExecuteNonQueryAsync();
        }

        void Identificar(Guid actor)
        {
            var token = new JwtSecurityToken("prueba","almacen",[new Claim("sub",actor.ToString()),
                new Claim("permiso","almacen.alertas.leer"),new Claim("permiso","almacen.alertas.gestionar")],
                expires:DateTime.UtcNow.AddMinutes(5),signingCredentials:new SigningCredentials(firma,SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
        }

        async Task<JsonElement> Esperar(Guid id,Func<JsonElement,bool> cumple)
        {
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            while (true)
            {
                var alertas = await api.GetFromJsonAsync<JsonElement[]>($"/api/alertas?id={id}",plazo.Token);
                if (alertas is [var alerta] && cumple(alerta)) return alerta;
                await Task.Delay(150,plazo.Token);
            }
        }
    }
}
