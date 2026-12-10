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
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConCapturaFisicaAttribute : FactAttribute
{
    public ConCapturaFisicaAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU27")!="1")
            Skip="Requiere una base aislada con migraciones 011 y 012, conexiones admin, escritor y replica.";
    }
}

public sealed class CapturaFisicaHttpTests
{
    [ConCapturaFisica]
    public async Task CuentaSinAjustarSaldoYConservaIncidenciasSeriesYCero()
    {
        var escritor=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var articulo=Guid.NewGuid();
        var lote=Guid.NewGuid();
        var inesperado=Guid.NewGuid();
        var articuloEquipo=Guid.NewGuid();
        var equipo=Guid.NewGuid();
        var zona=Guid.NewGuid();
        var zonaCero=Guid.NewGuid();
        var saldo=Guid.NewGuid();
        var inventario=Guid.NewGuid();
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
               SELECT @a,left(@a::text,20),'Prueba CU-27',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
               SELECT @s,left(@s::text,20),'Inesperado CU-27',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
               SELECT @ae,left(@ae::text,20),'Equipo CU-27',id,'PZA','EQUIPO' FROM almacen.categoria WHERE clave='EQUIPO';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@z,left(@z::text,20),'CENTRAL'),(@z0,left(@z0::text,20),'CENTRAL');
            INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(@l,@a,'L1');
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e,@a,@l,@z,30);
            INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@a,@l,@z0,0);
            INSERT INTO almacen.equipo_hospitalario(id,articulo_id,numero_inventario,numero_serie,ubicacion_id)
               VALUES(@eq,@ae,@eq::text,'SERIE-CU27',@z);
            """);
        preparar.Parameters.AddWithValue("a",articulo);
        preparar.Parameters.AddWithValue("l",lote);
        preparar.Parameters.AddWithValue("s",inesperado);
        preparar.Parameters.AddWithValue("ae",articuloEquipo);
        preparar.Parameters.AddWithValue("eq",equipo);
        preparar.Parameters.AddWithValue("z",zona);
        preparar.Parameters.AddWithValue("z0",zonaCero);
        preparar.Parameters.AddWithValue("e",saldo);
        await preparar.ExecuteNonQueryAsync();
        using var app=new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"]=escritor,
                ["ConnectionStrings:AlmacenLectura"]=lector
            }));
            host.ConfigureServices(services=>services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme="PruebaCU27";
                options.DefaultChallengeScheme="PruebaCU27";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaCU27",_=>{}));
        });
        using var cliente=app.CreateClient();
        const string baseRuta="/api/inventarios-fisicos";
        var ruta=$"{baseRuta}/{inventario}/capturas";
        var plan=new PlanInventarioFisico(inventario,inventario.ToString("N")[..20],"GENERAL",DateOnly.FromDateTime(DateTime.UtcNow),
            IdentidadPrueba.Usuario,[zona,zonaCero],[],[IdentidadPrueba.Usuario]);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(baseRuta,plan)).StatusCode);
        var material=new DatosCapturaFisica(Guid.NewGuid(),zona,"MATERIAL",articulo,lote,null,28,"Conteo original",null,null,null);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,material)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Contar-Prueba","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,material)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsync($"{baseRuta}/{inventario}/apertura",null)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Otro-Contador","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,material)).StatusCode);
        cliente.DefaultRequestHeaders.Remove("X-Otro-Contador");
        var incompleta=material with { Id=Guid.NewGuid(),Cantidad=null,Incidencia="INCOMPLETO",Observacion="Falta terminar el conteo" };
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,incompleta)).StatusCode);
        material=material with { ResuelveId=incompleta.Id };
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,material with { UbicacionId=Guid.NewGuid() })).StatusCode);
        var simultaneas=await Task.WhenAll(cliente.PostAsJsonAsync(ruta,material),cliente.PostAsJsonAsync(ruta,material));
        Assert.All(simultaneas,r=>Assert.Equal(HttpStatusCode.OK,r.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,material with { Cantidad=29 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,material with { Id=Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await cliente.PostAsJsonAsync(ruta,material with { Id=Guid.NewGuid(),Cantidad=-1 })).StatusCode);
        var incidencia=new DatosCapturaFisica(Guid.NewGuid(),zona,"MATERIAL",null,null,null,null,
            "Etiqueta ilegible","SIN_REFERENCIA","CAJA-ENCONTRADA",null);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,incidencia)).StatusCode);
        var capturaEquipo=new DatosCapturaFisica(Guid.NewGuid(),zona,"EQUIPO",articuloEquipo,null,equipo,1,
            "Serie verificada",null,"SERIE-CU27",null);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,capturaEquipo with { Cantidad=2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,capturaEquipo)).StatusCode);
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement consulta;
        while(true)
        {
            using var respuesta=await cliente.GetAsync(ruta,plazo.Token);
            respuesta.EnsureSuccessStatusCode();
            consulta=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(consulta.GetProperty("capturas").GetArrayLength()==4) break;
            await Task.Delay(100,plazo.Token);
        }
        Assert.True(consulta.GetProperty("zonas").EnumerateArray().Single(z=>z.GetProperty("ubicacionId").GetGuid()==zona).GetProperty("pendiente").GetBoolean());
        var aclarada=new DatosCapturaFisica(Guid.NewGuid(),zona,"MATERIAL",inesperado,null,null,5,
            "Se identifico el material",null,"CAJA-ENCONTRADA",incidencia.Id);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,aclarada)).StatusCode);
        var vacia=new DatosCapturaFisica(Guid.NewGuid(),zonaCero,"ZONA_VACIA",null,null,null,0,
            "Se reviso la ubicacion vacia",null,null,null);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,vacia)).StatusCode);
        while(true)
        {
            consulta=await cliente.GetFromJsonAsync<JsonElement>(ruta,plazo.Token);
            if(consulta.GetProperty("capturas").GetArrayLength()==6) break;
            await Task.Delay(100,plazo.Token);
        }
        var capturas=consulta.GetProperty("capturas").EnumerateArray().ToArray();
        var original=capturas.Single(c=>c.GetProperty("id").GetGuid()==material.Id);
        Assert.Equal(30m,original.GetProperty("cantidad_corte").GetDecimal());
        Assert.Equal(28m,original.GetProperty("cantidad").GetDecimal());
        Assert.Equal(-2m,original.GetProperty("diferencia").GetDecimal());
        Assert.Equal(aclarada.Id,capturas.Single(c=>c.GetProperty("id").GetGuid()==incidencia.Id).GetProperty("resueltaPor").GetGuid());
        Assert.True(capturas.Single(c=>c.GetProperty("id").GetGuid()==aclarada.Id).GetProperty("inesperado").GetBoolean());
        Assert.Equal("SERIE-CU27",capturas.Single(c=>c.GetProperty("id").GetGuid()==capturaEquipo.Id)
            .GetProperty("identificacion").GetProperty("numeroSerie").GetString());
        Assert.All(consulta.GetProperty("zonas").EnumerateArray(),z=>Assert.False(z.GetProperty("pendiente").GetBoolean()));
        await using var verificar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e),
                   (SELECT cantidad_sistema FROM almacen.conteo_detalle WHERE conteo_id=@c AND articulo_id=@a AND ubicacion_id=@z),
                   (SELECT cantidad_contada FROM almacen.conteo_detalle WHERE conteo_id=@c AND articulo_id=@a AND ubicacion_id=@z),
                   (SELECT count(*) FROM almacen.movimiento WHERE articulo_id IN (@a,@s,@ae)),
                   (SELECT count(*) FROM almacen.existencia WHERE articulo_id=@s),
                   (SELECT ubicacion_id FROM almacen.equipo_hospitalario WHERE id=@eq)
            """);
        verificar.Parameters.AddWithValue("e",saldo);
        verificar.Parameters.AddWithValue("c",inventario);
        verificar.Parameters.AddWithValue("a",articulo);
        verificar.Parameters.AddWithValue("s",inesperado);
        verificar.Parameters.AddWithValue("ae",articuloEquipo);
        verificar.Parameters.AddWithValue("eq",equipo);
        verificar.Parameters.AddWithValue("z",zona);
        await using(var filas=await verificar.ExecuteReaderAsync())
        {
            Assert.True(await filas.ReadAsync());
            Assert.Equal(30m,filas.GetDecimal(0));
            Assert.Equal(30m,filas.GetDecimal(1));
            Assert.Equal(28m,filas.GetDecimal(2));
            Assert.Equal(0L,filas.GetInt64(3));
            Assert.Equal(0L,filas.GetInt64(4));
            Assert.Equal(zona,filas.GetGuid(5));
        }
        await using var cerrarCaptura=db.CreateCommand("UPDATE almacen.conteo_fisico SET estado='EN_REVISION' WHERE id=@id");
        cerrarCaptura.Parameters.AddWithValue("id",inventario);
        await cerrarCaptura.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,aclarada with { Id=Guid.NewGuid(),ResuelveId=null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,material)).StatusCode);
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var usuario=Request.Headers.ContainsKey("X-Otro-Contador") ? Guid.NewGuid() : Usuario;
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,usuario.ToString()),new("permiso","almacen.inventario.leer"),
                new("permiso","almacen.inventario.planificar"),new("permiso","almacen.inventario.abrir")};
            if(Request.Headers.ContainsKey("X-Contar-Prueba")) claims.Add(new("permiso","almacen.inventario.contar"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
