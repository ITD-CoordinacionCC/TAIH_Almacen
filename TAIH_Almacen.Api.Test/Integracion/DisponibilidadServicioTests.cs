using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CapacidadIntegracionesTests
{
    private sealed class LecturaServicio(Guid servicio) : ILecturaCapacidad
    {
        public int Atenciones { get; set; } = 4;
        public Task<JsonElement> Estimar(EstimarCapacidad consulta, CancellationToken cancellationToken)
            => Task.FromResult(JsonSerializer.SerializeToElement(new {
                servicioId = servicio, corte = DateTimeOffset.UtcNow, capacidad = Atenciones,
                insumos = new[] { new { clave = "GASA", incompleto = false, atenciones = Atenciones } },
                limitantes = new[] { "GASA" }, motivo = (string?)null
            }));
    }

    [Fact]
    public async Task ServicioConsultaSoloSuCoberturaYRecibeUnNuevoCorte()
    {
        var lectura = new LecturaServicio(a);
        using var baseApi = Fabrica();
        using var fabrica = baseApi.WithWebHostBuilder(host => host.ConfigureServices(s =>
            s.AddSingleton<ILecturaCapacidad>(lectura)));
        using var api = fabrica.CreateClient();
        var dia = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        string Ruta(Guid servicio) => $"/api/servicios/{servicio}/disponibilidad/{tipo}?desde={dia:yyyy-MM-dd}&hasta={dia:yyyy-MM-dd}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync(Ruta(a))).StatusCode);
        Identificar(api, "almacen.disponibilidad.leer");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync(Ruta(a))).StatusCode);
        void Autenticar(Guid servicio)
        {
            var claims = new[] { new Claim("permiso", "almacen.disponibilidad.leer"), new Claim("area_id", servicio.ToString()) };
            var token = new JwtSecurityToken("prueba", "almacen", claims, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        Autenticar(b);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync(Ruta(a))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync(Ruta(b))).StatusCode);
        Autenticar(a);
        var primera = await api.GetFromJsonAsync<DisponibilidadServicio>(Ruta(a));
        Assert.Equal(4m, primera!.Capacidad);
        lectura.Atenciones = 0;
        var actual = await api.GetFromJsonAsync<DisponibilidadServicio>(Ruta(a));
        Assert.Equal(0m, actual!.Capacidad);
        Assert.Equal(0m, Assert.Single(actual.Insumos).Atenciones);
        Assert.Equal("GASA", Assert.Single(actual.Limitantes));
        Assert.True(actual.FechaActualizacion >= primera.FechaActualizacion);
    }
}
