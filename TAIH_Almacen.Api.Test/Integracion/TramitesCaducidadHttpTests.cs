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

public sealed class ConTramitesCaducidadAttribute : FactAttribute
{
    public ConTramitesCaducidadAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU13")!="1")
            Skip="Requiere una base aislada con migraciones 003, 008, 009 y 010 y conexiones admin, escritor y replica.";
    }
}

public sealed class TramitesCaducidadHttpTests
{
    [ConTramitesCaducidad]
    public async Task CanjeYRedistribucionConservanReferenciasYSaldosAlReintentar()
    {
        var admin=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!;
        var escritor=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        var articulo=Guid.NewGuid();
        var ubicacion=Guid.NewGuid();
        var vencido=Guid.NewGuid();
        var vigente=Guid.NewGuid();
        var saldoVencido=Guid.NewGuid();
        var saldoVigente=Guid.NewGuid();
        var proveedor=Guid.NewGuid();
        await using var db=NpgsqlDataSource.Create(admin);
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
               SELECT @a,left(@a::text,20),'Prueba CU-13',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@u,left(@u::text,20),'CENTRAL');
            INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@l1,@a,'VENCIDO',current_date-1),(@l2,@a,'VIGENTE',current_date+5);
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad)
               VALUES(@e1,@a,@l1,@u,100),(@e2,@a,@l2,@u,50);
            INSERT INTO almacen.proveedor(id,razon_social) VALUES(@p,'Proveedor de prueba');
            """);
        preparar.Parameters.AddWithValue("a",articulo);
        preparar.Parameters.AddWithValue("u",ubicacion);
        preparar.Parameters.AddWithValue("l1",vencido);
        preparar.Parameters.AddWithValue("l2",vigente);
        preparar.Parameters.AddWithValue("e1",saldoVencido);
        preparar.Parameters.AddWithValue("e2",saldoVigente);
        preparar.Parameters.AddWithValue("p",proveedor);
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
                options.DefaultAuthenticateScheme="PruebaCU13";
                options.DefaultChallengeScheme="PruebaCU13";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaCU13",_=>{}));
        });
        using var cliente=app.CreateClient();
        const string ruta="/api/tramites-caducidad";
        var id=Guid.NewGuid();
        var datos=new DatosTramiteCaducidad(id,"CANJE",saldoVencido,10,"Proveedor externo",proveedor,id.ToString("N")[..20]);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Gestion-Prueba","1");
        using var plazoCandidatos=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while(true)
        {
            var candidatos=await cliente.GetFromJsonAsync<JsonElement>(ruta+"/candidatos",plazoCandidatos.Token);
            if(candidatos.EnumerateArray().Any(c=>c.GetProperty("existencia_id").GetGuid()==saldoVencido)) break;
            await Task.Delay(100,plazoCandidatos.Token);
        }
        for(var i=0;i<2;i++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with { Cantidad=11 })).StatusCode);
        var decision=new DecisionTramite(true,"Proveedor",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),"ACEPTACION-1","EVIDENCIA-1");
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta+$"/{id}/decision",decision)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsync(ruta+$"/{id}/salida",null)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Aprobacion-Prueba","1");
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta+$"/{id}/decision",decision)).StatusCode);
        for(var i=0;i<2;i++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsync(ruta+$"/{id}/salida",null)).StatusCode);

        var recepcion=new DatosRecepcion(Guid.NewGuid().ToString("N")[..20],proveedor,"REPOSICION-1",null,null,
            [new DatosPartidaRecepcion(articulo,"NUEVO",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(365)),10,"CORRECTA",ubicacion,null,false)]);
        using var creada=await cliente.PostAsJsonAsync("/api/recepciones",recepcion);
        Assert.Equal(HttpStatusCode.Created,creada.StatusCode);
        var recibo=await creada.Content.ReadFromJsonAsync<JsonElement>();
        var recepcionId=recibo.GetProperty("id").GetGuid();
        var detalle=recibo.GetProperty("partidas")[0].GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await cliente.PostAsJsonAsync($"/api/recepciones/{recepcionId}/validacion",
            new DatosValidacionRecepcion([new(detalle,10,0,0,null,null)]))).StatusCode);
        var reposicion=new ReposicionTramite(recepcionId,Guid.NewGuid());
        for(var i=0;i<2;i++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta+$"/{id}/reposiciones",reposicion)).StatusCode);
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement consulta;
        while(true)
        {
            using var respuesta=await cliente.GetAsync(ruta+$"/{id}",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            consulta=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(consulta.GetProperty("tramite").GetProperty("estado").GetString()=="REPUESTO") break;
            await Task.Delay(100,plazo.Token);
        }
        Assert.Equal(10m,Assert.Single(consulta.GetProperty("movimientosSalida").EnumerateArray()).GetProperty("cantidad").GetDecimal());
        var vinculo=Assert.Single(consulta.GetProperty("reposiciones").EnumerateArray());
        Assert.Equal(recepcionId,vinculo.GetProperty("vinculo").GetProperty("recepcion_id").GetGuid());
        Assert.Equal(10m,Assert.Single(vinculo.GetProperty("movimientos").EnumerateArray()).GetProperty("cantidad").GetDecimal());
        await using var comprobar=db.CreateCommand("SELECT cantidad,disponible FROM almacen.v_existencia_disponible WHERE id=@e");
        comprobar.Parameters.AddWithValue("e",saldoVencido);
        await using(var filas=await comprobar.ExecuteReaderAsync())
        {
            Assert.True(await filas.ReadAsync());
            Assert.Equal(90m,filas.GetDecimal(0));
            Assert.Equal(0m,filas.GetDecimal(1));
        }
        var rechazado=Guid.NewGuid();
        var redistribucion=new DatosTramiteCaducidad(rechazado,"REDISTRIBUCION",saldoVigente,5,"Destino autorizado",null,rechazado.ToString("N")[..20]);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,redistribucion)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta+$"/{rechazado}/decision",decision with { Aprobar=false,Emisor="Abasto",Referencia="NEGADA" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsync(ruta+$"/{rechazado}/salida",null)).StatusCode);
        var transferido=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta,redistribucion with { Id=transferido,FolioSalida=transferido.ToString("N")[..20] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta+$"/{transferido}/decision",decision with { Emisor="Abasto" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsync(ruta+$"/{transferido}/salida",null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync(ruta+$"/{transferido}/acuse",new AcuseTramite(false,"RECHAZO-DESTINO","EVIDENCIA-DESTINO"))).StatusCode);
        await using var saldoFinal=db.CreateCommand("SELECT cantidad FROM almacen.existencia WHERE id=@id");
        saldoFinal.Parameters.AddWithValue("id",saldoVigente);
        Assert.Equal(45m,await saldoFinal.ExecuteScalarAsync());
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims=new List<Claim>{ new(ClaimTypes.NameIdentifier,Usuario.ToString()) };
            if(Request.Headers.ContainsKey("X-Gestion-Prueba"))
            {
                claims.Add(new("permiso","almacen.caducidad.tramitar"));
                claims.Add(new("permiso","almacen.recepcion.gestionar"));
            }
            if(Request.Headers.ContainsKey("X-Aprobacion-Prueba")) claims.Add(new("permiso","almacen.caducidad.autorizar"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
