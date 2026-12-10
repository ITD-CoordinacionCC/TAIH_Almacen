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

public sealed class ConCierreInventarioAttribute : FactAttribute
{
    public ConCierreInventarioAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_CU29")!="1")
            Skip="Requiere una base aislada con migraciones 011 a 014 y conexiones admin, escritor y replica.";
    }
}

public sealed class CierreInventarioHttpTests
{
    private sealed record Escenario(Guid ConteoId,Guid ArticuloId,Guid SegundoArticuloId,Guid UbicacionId,Guid SaldoId,
        Guid CapturaId,Guid SegundaCapturaId,Guid DetalleId,Guid SegundoDetalleId,Guid InvestigacionId)
    {
        public AutorizacionCierreFisico Autorizacion() => new(Guid.NewGuid(),"DICTAMEN-AJUSTE","Control de inventarios de prueba",
        [
            new(CapturaId,DetalleId,null,InvestigacionId,30,28,"Diferencia investigada","EVIDENCIA-PRIMERO"),
            new(SegundaCapturaId,SegundoDetalleId,null,null,10,10,"Sin diferencia","EVIDENCIA-SEGUNDO")
        ]);
    }

    private static async Task<Escenario> Preparar(NpgsqlDataSource db)
    {
        var conteo=Guid.NewGuid();
        var a=Guid.NewGuid();
        var b=Guid.NewGuid();
        var zona=Guid.NewGuid();
        var saldo=Guid.NewGuid();
        var sufijo=Guid.NewGuid().ToString("N")[20..];
        var captura=Guid.Parse("10000000-0000-0000-0000-"+sufijo);
        var captura2=Guid.Parse("20000000-0000-0000-0000-"+sufijo);
        var investigacion=Guid.NewGuid();
        await using var cmd=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
               SELECT @a,left(@a::text,20),'Prueba CU-29 A',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
               SELECT @b,left(@b::text,20),'Prueba CU-29 B',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@z,left(@z::text,20),'CENTRAL');
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad) VALUES(@e,@a,@z,30);
            INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(@b,@z,10);
            SELECT almacen.planificar_inventario(@conteo,left(@conteo::text,20),'SELECTIVO',current_date,@contador,
               ARRAY[@z],ARRAY[@a,@b],ARRAY[@contador,@segundo],@contador);
            SELECT almacen.abrir_inventario(@conteo,@contador);
            SELECT almacen.capturar_inventario(@conteo,@cap,jsonb_build_object('tipo','MATERIAL','ubicacionId',@z,'articuloId',@a,'cantidad',28),@contador);
            SELECT almacen.capturar_inventario(@conteo,@cap2,jsonb_build_object('tipo','MATERIAL','ubicacionId',@z,'articuloId',@b,'cantidad',10),@contador);
            SELECT almacen.gestionar_investigacion(@inv,'ORDENAR',jsonb_build_object('capturaId',@cap,'contadorId',@segundo,'motivo','Diferencia de dos piezas'),@contador);
            SELECT almacen.gestionar_investigacion(@inv,'RECONTAR',jsonb_build_object('cantidad',28,'evidencia','EVIDENCIA-RECONTEO'),@segundo);
            SELECT almacen.gestionar_investigacion(@inv,'RESOLVER',jsonb_build_object('causa','Diferencia persistente','propuesta','Ajuste de dos piezas','evidencia','EVIDENCIA-CAUSA','autoridad','Control de inventarios'),@contador);
            """);
        cmd.Parameters.AddWithValue("conteo",conteo);
        cmd.Parameters.AddWithValue("a",a);
        cmd.Parameters.AddWithValue("b",b);
        cmd.Parameters.AddWithValue("z",zona);
        cmd.Parameters.AddWithValue("e",saldo);
        cmd.Parameters.AddWithValue("contador",IdentidadPrueba.Contador);
        cmd.Parameters.AddWithValue("segundo",IdentidadPrueba.Segundo);
        cmd.Parameters.AddWithValue("cap",captura);
        cmd.Parameters.AddWithValue("cap2",captura2);
        cmd.Parameters.AddWithValue("inv",investigacion);
        await cmd.ExecuteNonQueryAsync();
        await using var detalles=db.CreateCommand("SELECT id,articulo_id FROM almacen.conteo_detalle WHERE conteo_id=@id");
        detalles.Parameters.AddWithValue("id",conteo);
        await using var filas=await detalles.ExecuteReaderAsync();
        var primero=Guid.Empty;
        var segundo=Guid.Empty;
        while(await filas.ReadAsync())
        {
            if(filas.GetGuid(1)==a) primero=filas.GetGuid(0);
            else segundo=filas.GetGuid(0);
        }
        return new(conteo,a,b,zona,saldo,captura,captura2,primero,segundo,investigacion);
    }

    private static WebApplicationFactory<Program> CrearAplicacion()
        => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services=>services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme="PruebaCU29";
                options.DefaultChallengeScheme="PruebaCU29";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaCU29",_=>{}));
        });

    [ConCierreInventario]
    public async Task AjusteDeDosYCierreSonAtomicosYNoSeDuplican()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var escenario=await Preparar(db);
        using var app=CrearAplicacion();
        using var cliente=app.CreateClient();
        var ruta=$"/api/inventarios-fisicos/{escenario.ConteoId}/cierre";
        var datos=escenario.Autorizacion();
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Permiso-Autorizar","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Autorizador","1");
        Assert.Equal(HttpStatusCode.BadRequest,(await cliente.PostAsJsonAsync(ruta,datos with { Evidencia="" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with
        {
            Partidas=[datos.Partidas[0] with { InvestigacionId=null },datos.Partidas[1]]
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with
        {
            Partidas=[datos.Partidas[0] with { CantidadAprobada=27 },datos.Partidas[1]]
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with
        {
            Partidas=[datos.Partidas[0],datos.Partidas[1] with { SaldoEsperado=9 }]
        })).StatusCode);
        await using var fallo=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e),
               (SELECT estado FROM almacen.conteo_fisico WHERE id=@c),
               (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@c),
               (SELECT count(*) FROM almacen.cierre_inventario_fisico WHERE conteo_id=@c)
            """);
        fallo.Parameters.AddWithValue("e",escenario.SaldoId);
        fallo.Parameters.AddWithValue("c",escenario.ConteoId);
        await using(var filas=await fallo.ExecuteReaderAsync())
        {
            Assert.True(await filas.ReadAsync());
            Assert.Equal(30m,filas.GetDecimal(0));
            Assert.Equal("EN_CONTEO",filas.GetString(1));
            Assert.Equal(0L,filas.GetInt64(2));
            Assert.Equal(0L,filas.GetInt64(3));
        }
        Assert.Equal(HttpStatusCode.NotFound,(await cliente.GetAsync(ruta)).StatusCode);
        var simultaneas=await Task.WhenAll(cliente.PostAsJsonAsync(ruta,datos),cliente.PostAsJsonAsync(ruta,datos));
        Assert.All(simultaneas,r=>Assert.Equal(HttpStatusCode.OK,r.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with { Evidencia="CAMBIADA" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with { OperacionId=Guid.NewGuid() })).StatusCode);
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement acta;
        while(true)
        {
            using var respuesta=await cliente.GetAsync(ruta,plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound)
            {
                await Task.Delay(100,plazo.Token);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            acta=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            break;
        }
        Assert.Equal("CERRADO",acta.GetProperty("inventario").GetProperty("estado").GetString());
        Assert.Equal(datos.OperacionId,acta.GetProperty("operacionId").GetGuid());
        Assert.Equal(IdentidadPrueba.Autorizador,acta.GetProperty("autorizadoPor").GetGuid());
        Assert.Equal(datos.OperacionId,Assert.Single(acta.GetProperty("investigaciones").EnumerateArray()).GetProperty("cierre_operacion_id").GetGuid());
        var aprobacion=acta.GetProperty("partidas").EnumerateArray().Single(p=>p.GetProperty("captura_id").GetGuid()==escenario.CapturaId);
        Assert.Equal(30m,aprobacion.GetProperty("saldo_previo").GetDecimal());
        Assert.Equal(28m,aprobacion.GetProperty("cantidad_aprobada").GetDecimal());
        Assert.Equal(-2m,aprobacion.GetProperty("diferencia").GetDecimal());
        await using var verificar=db.CreateCommand("""
            SELECT e.cantidad,m.tipo,m.cantidad,m.saldo_resultante,d.cantidad_sistema,d.cantidad_contada,d.ajuste_aplicado,
                (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@c),
                (SELECT count(*) FROM almacen.outbox_evento WHERE correlation_id=@op AND tipo_evento='almacen.inventario.cerrado')
            FROM almacen.existencia e JOIN almacen.movimiento m ON m.articulo_id=e.articulo_id AND m.referencia_id=@c
            JOIN almacen.conteo_detalle d ON d.id=@d WHERE e.id=@e
            """);
        verificar.Parameters.AddWithValue("c",escenario.ConteoId);
        verificar.Parameters.AddWithValue("op",datos.OperacionId);
        verificar.Parameters.AddWithValue("d",escenario.DetalleId);
        verificar.Parameters.AddWithValue("e",escenario.SaldoId);
        await using var resultado=await verificar.ExecuteReaderAsync();
        Assert.True(await resultado.ReadAsync());
        Assert.Equal(28m,resultado.GetDecimal(0));
        Assert.Equal("AJUSTE_NEGATIVO",resultado.GetString(1));
        Assert.Equal(2m,resultado.GetDecimal(2));
        Assert.Equal(28m,resultado.GetDecimal(3));
        Assert.Equal(30m,resultado.GetDecimal(4));
        Assert.Equal(28m,resultado.GetDecimal(5));
        Assert.True(resultado.GetBoolean(6));
        Assert.Equal(1L,resultado.GetInt64(7));
        Assert.Equal(1L,resultado.GetInt64(8));
    }

    [ConCierreInventario]
    public async Task MovimientoPosteriorAlReconteoMantieneElExpedienteAbierto()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var escenario=await Preparar(db);
        await using var mover=db.CreateCommand("""
            BEGIN;
            UPDATE almacen.existencia SET cantidad=cantidad+1 WHERE id=@e;
            INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
               VALUES('ENTRADA',@a,@z,1,31,'RECEPCION',@e,@z);
            COMMIT;
            """);
        mover.Parameters.AddWithValue("e",escenario.SaldoId);
        mover.Parameters.AddWithValue("a",escenario.ArticuloId);
        mover.Parameters.AddWithValue("z",escenario.UbicacionId);
        await mover.ExecuteNonQueryAsync();
        using var app=CrearAplicacion();
        using var cliente=app.CreateClient();
        cliente.DefaultRequestHeaders.Add("X-Permiso-Autorizar","1");
        cliente.DefaultRequestHeaders.Add("X-Autorizador","1");
        var ruta=$"/api/inventarios-fisicos/{escenario.ConteoId}/cierre";
        var datos=escenario.Autorizacion();
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos with
        {
            Partidas=[datos.Partidas[0] with { SaldoEsperado=31 },datos.Partidas[1]]
        })).StatusCode);
        await using var verificar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e),
                   (SELECT estado FROM almacen.conteo_fisico WHERE id=@c),
                   (SELECT count(*) FROM almacen.cierre_inventario_fisico WHERE conteo_id=@c),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@c)
            """);
        verificar.Parameters.AddWithValue("e",escenario.SaldoId);
        verificar.Parameters.AddWithValue("c",escenario.ConteoId);
        await using var filas=await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(31m,filas.GetDecimal(0));
        Assert.Equal("EN_CONTEO",filas.GetString(1));
        Assert.Equal(0L,filas.GetInt64(2));
        Assert.Equal(0L,filas.GetInt64(3));
    }


    [ConCierreInventario]
    public async Task SaldoRetenidoOIncidenciaPendienteImpidenElCierre()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var escenario=await Preparar(db);
        await using var retener=db.CreateCommand("INSERT INTO almacen.cuarentena(existencia_id,cantidad,motivo,registrado_por) VALUES(@e,29,'Revision',@actor)");
        retener.Parameters.AddWithValue("e",escenario.SaldoId);
        retener.Parameters.AddWithValue("actor",IdentidadPrueba.Contador);
        await retener.ExecuteNonQueryAsync();
        using var app=CrearAplicacion();
        using var cliente=app.CreateClient();
        cliente.DefaultRequestHeaders.Add("X-Permiso-Autorizar","1");
        cliente.DefaultRequestHeaders.Add("X-Autorizador","1");
        var ruta=$"/api/inventarios-fisicos/{escenario.ConteoId}/cierre";
        var datos=escenario.Autorizacion();
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta,datos)).StatusCode);
        await using var pendiente=db.CreateCommand("""
            UPDATE almacen.cuarentena SET resuelta_en=now(),resuelta_por=@actor,resolucion='Resuelta en prueba' WHERE existencia_id=@e;
            SELECT almacen.capturar_inventario(@conteo,@captura,jsonb_build_object('tipo','MATERIAL','ubicacionId',@zona,
                'incidencia','SIN_REFERENCIA','observacion','Material sin identificar','referencia','CAJA-ENCONTRADA'),@actor);
            """);
        pendiente.Parameters.AddWithValue("actor",IdentidadPrueba.Contador);
        pendiente.Parameters.AddWithValue("e",escenario.SaldoId);
        pendiente.Parameters.AddWithValue("conteo",escenario.ConteoId);
        pendiente.Parameters.AddWithValue("captura",Guid.NewGuid());
        pendiente.Parameters.AddWithValue("zona",escenario.UbicacionId);
        await pendiente.ExecuteNonQueryAsync();
        using var respuesta=await cliente.PostAsJsonAsync(ruta,datos);
        Assert.Equal(HttpStatusCode.Conflict,respuesta.StatusCode);
        var error=await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Faltan capturas",error.GetProperty("mensaje").GetString());
        await using var comprobar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE id=@e),
                   (SELECT estado FROM almacen.conteo_fisico WHERE id=@c),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@c),
                   (SELECT count(*) FROM almacen.cierre_inventario_fisico WHERE conteo_id=@c)
            """);
        comprobar.Parameters.AddWithValue("e",escenario.SaldoId);
        comprobar.Parameters.AddWithValue("c",escenario.ConteoId);
        await using var filas=await comprobar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(30m,filas.GetDecimal(0));
        Assert.Equal("EN_CONTEO",filas.GetString(1));
        Assert.Equal(0L,filas.GetInt64(2));
        Assert.Equal(0L,filas.GetInt64(3));
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Contador=Guid.NewGuid();
        internal static readonly Guid Segundo=Guid.NewGuid();
        internal static readonly Guid Autorizador=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var usuario=Request.Headers.ContainsKey("X-Autorizador") ? Autorizador : Contador;
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,usuario.ToString()),new("permiso","almacen.inventario.leer")};
            if(Request.Headers.ContainsKey("X-Permiso-Autorizar")) claims.Add(new("permiso","almacen.inventario.autorizar"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
