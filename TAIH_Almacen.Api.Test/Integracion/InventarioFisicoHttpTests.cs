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

public sealed class ConInventarioFisicoAttribute : FactAttribute
{
    public ConInventarioFisicoAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU26")!="1")
            Skip="Requiere base de prueba con migracion 011 y conexiones admin, escritor y replica.";
    }
}

public sealed class InventarioFisicoHttpTests
{
    [ConInventarioFisico]
    public async Task AperturaConservaFotoYCorteMientrasElSaldoSigueOperando()
    {
        var escritor=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var a=Guid.NewGuid();
        var lote=Guid.NewGuid();
        var zona=Guid.NewGuid();
        var zonaCero=Guid.NewGuid();
        var sub=Guid.NewGuid();
        var saldo=Guid.NewGuid();
        var id=Guid.NewGuid();
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
              SELECT @a,left(@a::text,20),'Prueba CU-26',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(@l,@a,'L1');
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@z,left(@z::text,20),'CENTRAL'),
               (@z0,left(@z0::text,20),'CENTRAL'),(@sub,left(@sub::text,20),'SUBALMACEN');
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e,@a,@l,@z,30);
            INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@a,@l,@z0,0),(@a,@l,@sub,900);
            INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
               VALUES('ENTRADA',@a,@l,@z,30,30,'RECEPCION',@e,@z);
            """);
        preparar.Parameters.AddWithValue("a",a);
        preparar.Parameters.AddWithValue("l",lote);
        preparar.Parameters.AddWithValue("z",zona);
        preparar.Parameters.AddWithValue("z0",zonaCero);
        preparar.Parameters.AddWithValue("sub",sub);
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
                options.DefaultAuthenticateScheme="PruebaCU26";
                options.DefaultChallengeScheme="PruebaCU26";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaCU26",_=>{}));
        });
        using var cliente=app.CreateClient();
        const string ruta="/api/inventarios-fisicos";
        var plan=new PlanInventarioFisico(id,id.ToString("N")[..20],"SELECTIVO",DateOnly.FromDateTime(DateTime.UtcNow),
            IdentidadPrueba.Usuario,[zona,zonaCero],[a],[IdentidadPrueba.Usuario]);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,plan)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Planificar-Prueba","1");
        for(var intento=0;intento<2;intento++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,plan)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,plan with { ProgramadoPara=plan.ProgramadoPara.AddDays(1) })).StatusCode);
        var fuera=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,plan with { Id=fuera,Folio=fuera.ToString("N")[..20],Ubicaciones=[sub] })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsync(ruta+$"/{id}/apertura",null)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Abrir-Prueba","1");
        var aperturas=await Task.WhenAll(cliente.PostAsync(ruta+$"/{id}/apertura",null),cliente.PostAsync(ruta+$"/{id}/apertura",null));
        Assert.All(aperturas,respuesta=>Assert.Equal(HttpStatusCode.OK,respuesta.StatusCode));
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement foto;
        while(true)
        {
            using var respuesta=await cliente.GetAsync(ruta+$"/{id}",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            foto=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(foto.GetProperty("inventario").GetProperty("estado").GetString()=="EN_CONTEO") break;
            await Task.Delay(100,plazo.Token);
        }
        var corte=foto.GetProperty("plan").GetProperty("corte_en").GetDateTimeOffset();
        var marca=foto.GetProperty("plan").GetProperty("movimiento_corte").GetInt64();
        var detalles=foto.GetProperty("foto").EnumerateArray().ToArray();
        Assert.Equal(2,detalles.Length);
        Assert.Equal(30m,detalles.Single(d=>d.GetProperty("ubicacion_id").GetGuid()==zona).GetProperty("cantidad_sistema").GetDecimal());
        Assert.Equal(0m,detalles.Single(d=>d.GetProperty("ubicacion_id").GetGuid()==zonaCero).GetProperty("cantidad_sistema").GetDecimal());
        Assert.Empty(foto.GetProperty("movimientosPosteriores").EnumerateArray());
        Assert.All(detalles,d=>Assert.Equal(JsonValueKind.Null,d.GetProperty("cantidad_contada").ValueKind));
        await using var urgente=db.CreateCommand("""
            BEGIN;
            UPDATE almacen.existencia SET cantidad=cantidad+3 WHERE id=@e;
            INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
              VALUES('ENTRADA',@a,@l,@z,3,33,'RECEPCION',@e,@z);
            COMMIT;
            """);
        urgente.Parameters.AddWithValue("e",saldo);
        urgente.Parameters.AddWithValue("a",a);
        urgente.Parameters.AddWithValue("l",lote);
        urgente.Parameters.AddWithValue("z",zona);
        await urgente.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsync(ruta+$"/{id}/apertura",null)).StatusCode);
        while(true)
        {
            foto=await cliente.GetFromJsonAsync<JsonElement>(ruta+$"/{id}",plazo.Token);
            if(foto.GetProperty("movimientosPosteriores").GetArrayLength()==1) break;
            await Task.Delay(100,plazo.Token);
        }
        Assert.Equal(corte,foto.GetProperty("plan").GetProperty("corte_en").GetDateTimeOffset());
        Assert.Equal(marca,foto.GetProperty("plan").GetProperty("movimiento_corte").GetInt64());
        Assert.Equal(30m,foto.GetProperty("foto").EnumerateArray().Single(d=>d.GetProperty("ubicacion_id").GetGuid()==zona).GetProperty("cantidad_sistema").GetDecimal());
        var movimiento=Assert.Single(foto.GetProperty("movimientosPosteriores").EnumerateArray());
        Assert.Equal(3m,movimiento.GetProperty("cantidad").GetDecimal());
        Assert.True(movimiento.GetProperty("id").GetInt64()>marca);
        await using var comprobar=db.CreateCommand("SELECT cantidad FROM almacen.existencia WHERE id=@e");
        comprobar.Parameters.AddWithValue("e",saldo);
        Assert.Equal(33m,await comprobar.ExecuteScalarAsync());
        var historico=Guid.NewGuid();
        await using var legado=db.CreateCommand("""
            INSERT INTO almacen.conteo_fisico(id,folio,tipo,programado_para,responsable_id)
               VALUES(@id,left(@id::text,20),'GENERAL',current_date,@actor)
            """);
        legado.Parameters.AddWithValue("id",historico);
        legado.Parameters.AddWithValue("actor",IdentidadPrueba.Usuario);
        await legado.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsync(ruta+$"/{historico}/apertura",null)).StatusCode);
        while(true)
        {
            using var respuesta=await cliente.GetAsync(ruta+$"/{historico}",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            var previo=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            Assert.Equal(JsonValueKind.Null,previo.GetProperty("plan").ValueKind);
            break;
        }
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,Usuario.ToString()),new("permiso","almacen.inventario.leer")};
            if(Request.Headers.ContainsKey("X-Planificar-Prueba")) claims.Add(new("permiso","almacen.inventario.planificar"));
            if(Request.Headers.ContainsKey("X-Abrir-Prueba")) claims.Add(new("permiso","almacen.inventario.abrir"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
