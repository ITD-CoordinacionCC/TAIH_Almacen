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
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;



public sealed class ConRotacionAttribute : FactAttribute
{
    public ConRotacionAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU12")!="1")
            Skip="Requiere base de prueba con migracion 009 y conexiones admin, escritor y replica.";
    }
}
public sealed class RotacionHttpTests
{
    [ConRotacion]
    public async Task SeleccionYExcepcionRespetanElegibilidad()
    {

        var admin=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!;
        var escritor=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")!;
        var a=Guid.NewGuid(); var u=Guid.NewGuid(); var r=Guid.NewGuid(); var d=Guid.NewGuid();
        var primero=Guid.NewGuid(); var segundo=Guid.NewGuid(); var temprano=Guid.NewGuid(); var tardio=Guid.NewGuid();
        await using var db=NpgsqlDataSource.Create(admin);
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
              SELECT @a,left(@a::text,20),'Prueba CU-12',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@u,left(@u::text,20),'CENTRAL');
            INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@l1,@a,'PRIMERO',almacen.fecha_operativa()+5),(@l2,@a,'SEGUNDO',almacen.fecha_operativa()+20);
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e1,@a,@l1,@u,10),(@e2,@a,@l2,@u,20);
            INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id,ocurrido_en)
              VALUES('ENTRADA',@a,@l1,@u,10,10,'RECEPCION',@r,@u,now()-interval '1 day'),
                    ('ENTRADA',@a,@l2,@u,20,20,'RECEPCION',@r,@u,now()-interval '2 days');
            INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado)
              VALUES(@r,left(@r::text,20),@u,'PISO',@u,'AUTORIZADA');
            INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada) VALUES(@d,@r,@a,15,15);
            """);
        preparar.Parameters.AddWithValue("a",a); preparar.Parameters.AddWithValue("u",u);
        preparar.Parameters.AddWithValue("r",r); preparar.Parameters.AddWithValue("d",d);
        preparar.Parameters.AddWithValue("l1",primero); preparar.Parameters.AddWithValue("l2",segundo);
        preparar.Parameters.AddWithValue("e1",temprano); preparar.Parameters.AddWithValue("e2",tardio);
        await preparar.ExecuteNonQueryAsync();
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



        var ruta=$"/api/rotacion/{d}?diasMinimosDestino=0";
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CandidatoRotacion[] filas;
        do
        {
            filas=(await cliente.GetFromJsonAsync<CandidatoRotacion[]>(ruta,plazo.Token))!;
            if(filas.Length==0) await Task.Delay(100,plazo.Token);
        } while(filas.Length==0);
        Assert.Equal(temprano,filas[0].ExistenciaId);
        Assert.Equal(10m,filas[0].Sugerida);
        Assert.Equal(5m,filas[1].Sugerida);
        var vida=(await cliente.GetFromJsonAsync<CandidatoRotacion[]>($"/api/rotacion/{d}?diasMinimosDestino=10"))!;
        Assert.Equal(tardio,Assert.Single(vida).ExistenciaId);
        var excepcion=new DatosExcepcionRotacion(Guid.NewGuid(),d,tardio,0,15,"Destino acepta lote alterno");
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync("/api/rotacion/excepciones",excepcion)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Operador-Prueba","1");
        for(var i=0;i<2;i++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync("/api/rotacion/excepciones",excepcion)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/rotacion/excepciones",excepcion with { Motivo="Otro" })).StatusCode);
        await using var auditar=db.CreateCommand("SELECT count(*) FROM almacen.bitacora WHERE entidad_id=@id");
        auditar.Parameters.AddWithValue("id",excepcion.OperacionId);
        Assert.Equal(1L,await auditar.ExecuteScalarAsync());
        await using var cambiar=db.CreateCommand("""
            UPDATE almacen.articulo SET controla_caducidad=false WHERE id=@a;
            UPDATE almacen.lote SET caducidad=null WHERE articulo_id=@a;
            """);
        cambiar.Parameters.AddWithValue("a",a);
        await cambiar.ExecuteNonQueryAsync();
        cliente.DefaultRequestHeaders.Remove("X-Operador-Prueba");
        do
        {
            filas=(await cliente.GetFromJsonAsync<CandidatoRotacion[]>(ruta,plazo.Token))!;
            if(filas[0].ExistenciaId!=tardio) await Task.Delay(100,plazo.Token);
        } while(filas[0].ExistenciaId!=tardio);
        Assert.Equal(15m,filas[0].Sugerida);
        await using var bloquear=db.CreateCommand("""
            INSERT INTO almacen.cuarentena(existencia_id,cantidad,motivo,registrado_por) VALUES(@e1,10,'Revision',@u);
            INSERT INTO almacen.reserva_inventario(requisicion_detalle_id,existencia_id,cantidad,creado_por) VALUES(@d,@e2,20,@u);
            """);
        bloquear.Parameters.AddWithValue("e1",temprano);
        bloquear.Parameters.AddWithValue("e2",tardio);
        bloquear.Parameters.AddWithValue("d",d);
        bloquear.Parameters.AddWithValue("u",u);
        await bloquear.ExecuteNonQueryAsync();
        do
        {
            filas=(await cliente.GetFromJsonAsync<CandidatoRotacion[]>(ruta,plazo.Token))!;
            if(filas.Length>0) await Task.Delay(100,plazo.Token);
        } while(filas.Length>0);
        Assert.Empty(filas);
        cliente.DefaultRequestHeaders.Add("X-Operador-Prueba","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/rotacion/excepciones",
            excepcion with { OperacionId=Guid.NewGuid() })).StatusCode);
    }
    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        internal static readonly Guid Usuario = Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Usuario.ToString()),
                new Claim("permiso", Request.Headers.ContainsKey("X-Operador-Prueba") ? "almacen.rotacion.aprobar" : "almacen.inventario.leer")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme.Name)));
        }
    }
}
