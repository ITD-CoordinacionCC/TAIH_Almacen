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

public sealed class ConInvestigacionConteoAttribute : FactAttribute
{
    public ConInvestigacionConteoAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU28")!="1")
            Skip="Requiere una base aislada con migraciones 011 a 013 y conexiones admin, escritor y replica.";
    }
}

public sealed class InvestigacionConteoHttpTests
{
    [ConInvestigacionConteo]
    public async Task ReconteoIndependienteConciliaMovimientosYConservaElOriginal()
    {
        var escritor=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var articulo=Guid.NewGuid();
        var zona=Guid.NewGuid();
        var saldo=Guid.NewGuid();
        var conteo=Guid.NewGuid();
        var captura=Guid.NewGuid();
        var investigacion=Guid.NewGuid();
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
               SELECT @a,left(@a::text,20),'Prueba CU-28',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@z,left(@z::text,20),'CENTRAL');
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad) VALUES(@e,@a,@z,30);
            """);
        preparar.Parameters.AddWithValue("a",articulo);
        preparar.Parameters.AddWithValue("z",zona);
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
                options.DefaultAuthenticateScheme="PruebaCU28";
                options.DefaultChallengeScheme="PruebaCU28";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaCU28",_=>{}));
        });
        using var cliente=app.CreateClient();
        const string inventarios="/api/inventarios-fisicos";
        const string ruta="/api/investigaciones-conteo";
        var plan=new PlanInventarioFisico(conteo,conteo.ToString("N")[..20],"SELECTIVO",DateOnly.FromDateTime(DateTime.UtcNow),
            IdentidadPrueba.Primero,[zona],[articulo],[IdentidadPrueba.Primero,IdentidadPrueba.Segundo]);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(inventarios,plan)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsync($"{inventarios}/{conteo}/apertura",null)).StatusCode);
        var original=new DatosCapturaFisica(captura,zona,"MATERIAL",articulo,null,null,28,"Original",null,null,null);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{inventarios}/{conteo}/capturas",original)).StatusCode);
        var orden=new OrdenReconteo(investigacion,captura,IdentidadPrueba.Segundo,"Diferencia de dos piezas");
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,orden)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Investigar-Prueba","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,orden with { ContadorId=IdentidadPrueba.Primero })).StatusCode);
        for(var intento=0;intento<2;intento++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,orden)).StatusCode);
        var reconteo=new DatosReconteo(29,"EVIDENCIA-RECONTEO","Verificacion independiente");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/reconteo",reconteo)).StatusCode);
        await using var entrada=db.CreateCommand("""
            BEGIN;
            UPDATE almacen.existencia SET cantidad=cantidad+3 WHERE id=@e;
            INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
               VALUES('ENTRADA',@a,@z,3,33,'RECEPCION',@e,@z);
            COMMIT;
            """);
        entrada.Parameters.AddWithValue("e",saldo);
        entrada.Parameters.AddWithValue("a",articulo);
        entrada.Parameters.AddWithValue("z",zona);
        await entrada.ExecuteNonQueryAsync();
        cliente.DefaultRequestHeaders.Add("X-Segundo-Contador","1");
        for(var intento=0;intento<2;intento++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/reconteo",reconteo)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/reconteo",reconteo with { Cantidad=30 })).StatusCode);
        var resolucion=new ResolucionInvestigacion("Diferencia persistente","Revisar ajuste de cuatro piezas","EVIDENCIA-INVESTIGACION",null);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/resolucion",resolucion)).StatusCode);
        cliente.DefaultRequestHeaders.Remove("X-Segundo-Contador");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/resolucion",resolucion)).StatusCode);
        resolucion=resolucion with { Autoridad="Control de inventarios de prueba" };
        for(var intento=0;intento<2;intento++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{investigacion}/resolucion",resolucion)).StatusCode);
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement consulta;
        while(true)
        {
            using var respuesta=await cliente.GetAsync($"{ruta}/{investigacion}",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            consulta=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(consulta.GetProperty("investigacion").GetProperty("estado").GetString()=="ESCALADA") break;
            await Task.Delay(100,plazo.Token);
        }
        Assert.Equal(28m,consulta.GetProperty("original").GetProperty("cantidad").GetDecimal());
        Assert.Equal(-2m,consulta.GetProperty("original").GetProperty("diferencia").GetDecimal());
        var nuevo=consulta.GetProperty("reconteo");
        Assert.Equal(29m,nuevo.GetProperty("cantidad").GetDecimal());
        Assert.Equal(33m,nuevo.GetProperty("cantidad_conciliada").GetDecimal());
        Assert.Equal(-4m,nuevo.GetProperty("diferencia").GetDecimal());
        Assert.Equal(IdentidadPrueba.Segundo,nuevo.GetProperty("responsable").GetGuid());
        Assert.Equal(3m,Assert.Single(nuevo.GetProperty("movimientos").EnumerateArray()).GetProperty("cantidad").GetDecimal());
        var segunda=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,orden with { Id=segunda,Motivo="Comprobar la conciliacion" })).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Segundo-Contador","1");
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{segunda}/reconteo",reconteo with { Cantidad=33 })).StatusCode);
        cliente.DefaultRequestHeaders.Remove("X-Segundo-Contador");
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{segunda}/resolucion",
            new ResolucionInvestigacion("Error de conteo original","Sin ajuste","EVIDENCIA-CONCILIADA",null))).StatusCode);
        var sinOrigen=Guid.NewGuid();
        var capturaPendiente=new DatosCapturaFisica(sinOrigen,zona,"MATERIAL",null,null,null,null,
            "Sin identificacion","SIN_REFERENCIA","CAJA-SIN-ORIGEN",null);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{inventarios}/{conteo}/capturas",capturaPendiente)).StatusCode);
        var investigacionOrigen=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,
            new OrdenReconteo(investigacionOrigen,sinOrigen,IdentidadPrueba.Segundo,"Investigar procedencia"))).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Segundo-Contador","1");
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{investigacionOrigen}/reconteo",
            new DatosReconteo(5,"EVIDENCIA-SIN-ORIGEN","Se encontraron cinco unidades"))).StatusCode);
        cliente.DefaultRequestHeaders.Remove("X-Segundo-Contador");
        var escalarOrigen=new ResolucionInvestigacion("Origen desconocido","Verificar con responsable","EVIDENCIA-ORIGEN",null);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"{ruta}/{investigacionOrigen}/resolucion",escalarOrigen)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"{ruta}/{investigacionOrigen}/resolucion",
            escalarOrigen with { Autoridad="Responsable de prueba" })).StatusCode);
        await using var verificar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e),
                   (SELECT cantidad FROM almacen.captura_inventario_fisico WHERE id=@c),
                   (SELECT cantidad_contada FROM almacen.conteo_detalle WHERE conteo_id=@conteo),
                   (SELECT count(*) FROM almacen.reconteo_fisico WHERE investigacion_id IN (@i,@i2)),
                   (SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id=@i),
                   (SELECT estado FROM almacen.investigacion_conteo WHERE id=@i2),
                   (SELECT count(*) FROM almacen.movimiento WHERE articulo_id=@a)
            """);
        verificar.Parameters.AddWithValue("e",saldo);
        verificar.Parameters.AddWithValue("c",captura);
        verificar.Parameters.AddWithValue("conteo",conteo);
        verificar.Parameters.AddWithValue("i",investigacion);
        verificar.Parameters.AddWithValue("i2",segunda);
        verificar.Parameters.AddWithValue("a",articulo);
        await using var filas=await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(33m,filas.GetDecimal(0));
        Assert.Equal(28m,filas.GetDecimal(1));
        Assert.Equal(28m,filas.GetDecimal(2));
        Assert.Equal(2L,filas.GetInt64(3));
        Assert.Equal(1L,filas.GetInt64(4));
        Assert.Equal("CONCILIADA",filas.GetString(5));
        Assert.Equal(1L,filas.GetInt64(6));
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Primero=Guid.NewGuid();
        internal static readonly Guid Segundo=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var usuario=Request.Headers.ContainsKey("X-Segundo-Contador") ? Segundo : Primero;
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,usuario.ToString()),new("permiso","almacen.inventario.leer"),
                new("permiso","almacen.inventario.planificar"),new("permiso","almacen.inventario.abrir"),new("permiso","almacen.inventario.contar")};
            if(Request.Headers.ContainsKey("X-Investigar-Prueba")) claims.Add(new("permiso","almacen.inventario.investigar"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
