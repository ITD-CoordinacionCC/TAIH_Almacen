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

public sealed class ConOrigenesRecepcionAttribute : FactAttribute
{
    public ConOrigenesRecepcionAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_ORIGENES")!="1")
            Skip="Requiere esquema actualizado hasta 015 y conexiones admin, escritor y replica.";
    }
}
public sealed class OrigenRecepcionHttpTests
{
    [ConOrigenesRecepcion]
    public async Task DonacionYCanjeExigenOrigenAutorizadoYAcreditanUnaVez()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var a=Guid.NewGuid();
        var b=Guid.NewGuid();
        var zona=Guid.NewGuid();
        var proveedor=Guid.NewGuid();
        var tramite=Guid.NewGuid();
        var saldo=Guid.NewGuid();
        var lote=Guid.NewGuid();
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
              SELECT @a,left(@a::text,20),'Donacion de prueba',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
              SELECT @b,left(@b::text,20),'Canje de prueba',id,'PZA',true,true FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@z,left(@z::text,20),'CENTRAL');
            INSERT INTO almacen.proveedor(id,razon_social) VALUES(@p,'Proveedor de prueba');
            INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@l,@b,'VENCIDO',current_date-1);
            INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e,@b,@l,@z,10);
            SELECT almacen.crear_tramite_caducidad(@t,'CANJE',@e,5,'PROVEEDOR',@p,left(@t::text,20),@actor);
            SELECT almacen.resolver_tramite_caducidad(@t,true,'Proveedor',current_date-1,'ACEPTACION','EVIDENCIA',@actor);
            SELECT almacen.despachar_tramite_caducidad(@t,@actor);
            """);
        preparar.Parameters.AddWithValue("a",a);
        preparar.Parameters.AddWithValue("b",b);
        preparar.Parameters.AddWithValue("z",zona);
        preparar.Parameters.AddWithValue("p",proveedor);
        preparar.Parameters.AddWithValue("l",lote);
        preparar.Parameters.AddWithValue("e",saldo);
        preparar.Parameters.AddWithValue("t",tramite);
        preparar.Parameters.AddWithValue("actor",IdentidadPrueba.Usuario);
        await preparar.ExecuteNonQueryAsync();
        using var app=new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services=>services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme="PruebaOrigenes";
                options.DefaultChallengeScheme="PruebaOrigenes";
            }).AddScheme<AuthenticationSchemeOptions,IdentidadPrueba>("PruebaOrigenes",_=>{}));
        });
        using var cliente=app.CreateClient();
        var id=Guid.NewGuid();
        var donacion=new DatosRecepcionOrigen(id,"DONACION","Donante externo",id.ToString(),id.ToString("N")[..20],null,null,
            [new DatosPartidaRecepcion(a,null,null,100,"CORRECTA",zona,null,false)]);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync("/api/recepciones/origenes",donacion)).StatusCode);
        using var repetida=await cliente.PostAsJsonAsync("/api/recepciones/origenes",donacion with { Id=Guid.NewGuid() });
        repetida.EnsureSuccessStatusCode();
        Assert.Equal(id,(await repetida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recepcionId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/recepciones/origenes",donacion with
        {
            Partidas=[donacion.Partidas[0] with { Recibida=101 }]
        })).StatusCode);
        await using var detalleCmd=db.CreateCommand("SELECT id FROM almacen.recepcion_detalle WHERE recepcion_id=@r");
        detalleCmd.Parameters.AddWithValue("r",id);
        var detalle=Assert.IsType<Guid>(await detalleCmd.ExecuteScalarAsync());
        Assert.Equal(HttpStatusCode.NoContent,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/validacion",
            new DatosValidacionRecepcion([new(detalle,95,5,0,"Danadas","Separadas")]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/validacion",
            new DatosValidacionRecepcion([new(detalle,95,5,0,"Danadas","Separadas")]))).StatusCode);
        var operacion=new DatosConfirmacionRecepcion(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/confirmacion",operacion)).StatusCode);
        var revision=new RevisionOrigen(true,"DOC-DONACION",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),"Donante","EVIDENCIA","Condiciones verificadas",false);
        Assert.Equal(HttpStatusCode.Forbidden,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/origen/revision",revision)).StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Revisar-Origen","1");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/origen/revision",revision)).StatusCode);
        revision=revision with { RestriccionesVerificadas=true };
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/origen/revision",revision)).StatusCode);
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/recepciones/{id}/confirmacion",operacion)).StatusCode);
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement origen;
        while(true)
        {
            using var respuesta=await cliente.GetAsync($"/api/recepciones/{id}/origen",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound) { await Task.Delay(100,plazo.Token); continue; }
            respuesta.EnsureSuccessStatusCode();
            origen=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(origen.GetProperty("confirmada").GetBoolean()) break;
            await Task.Delay(100,plazo.Token);
        }
        Assert.Equal("DONACION",origen.GetProperty("origen").GetProperty("tipo").GetString());
        Assert.Equal("AUTORIZADO",origen.GetProperty("origen").GetProperty("estado").GetString());
        Assert.Equal(95m,Assert.Single(origen.GetProperty("partidas").EnumerateArray()).GetProperty("cantidad_aceptada").GetDecimal());
        var canjeId=Guid.NewGuid();
        var canje=new DatosRecepcionOrigen(canjeId,"CANJE","Proveedor externo",canjeId.ToString(),canjeId.ToString("N")[..20],proveedor,tramite,
            [new DatosPartidaRecepcion(b,"NUEVO",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(365)),5,"CORRECTA",zona,null,false)]);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync("/api/recepciones/origenes",canje)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/recepciones/origenes",donacion with { Id=canjeId })).StatusCode);
        detalleCmd.Parameters["r"].Value=canjeId;
        var detalleCanje=Assert.IsType<Guid>(await detalleCmd.ExecuteScalarAsync());
        Assert.Equal(HttpStatusCode.NoContent,(await cliente.PostAsJsonAsync($"/api/recepciones/{canjeId}/validacion",
            new DatosValidacionRecepcion([new(detalleCanje,5,0,0,null,null)]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/recepciones/{canjeId}/origen/revision",
            revision with { Documento="DOC-CANJE",Emisor="Proveedor" })).StatusCode);
        var reposicion=new ReposicionTramite(canjeId,Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{canjeId}/confirmacion",
            new DatosConfirmacionRecepcion(reposicion.OperacionId))).StatusCode);
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/tramites-caducidad/{tramite}/reposiciones",reposicion)).StatusCode);
        await using var comprobar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE articulo_id=@a AND ubicacion_id=@z),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r),
                   (SELECT cantidad FROM almacen.existencia e JOIN almacen.lote l ON l.id=e.lote_id WHERE e.articulo_id=@b AND l.lote='NUEVO'),
                   (SELECT disponible FROM almacen.v_existencia_disponible WHERE id=@e),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@canje),
                   (SELECT count(*) FROM almacen.origen_recepcion WHERE recepcion_id=@r),
                   (SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id=@r AND tipo_evento='almacen.recepcion.origen_pendiente'),
                   (SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id=@r AND tipo_evento='almacen.recepcion.diferencias_origen'),
                   (SELECT (payload->'diferencias'->0->>'rechazada')::numeric FROM almacen.outbox_evento
                     WHERE agregado_id=@r AND tipo_evento='almacen.recepcion.diferencias_origen')
            """);
        comprobar.Parameters.AddWithValue("a",a);
        comprobar.Parameters.AddWithValue("b",b);
        comprobar.Parameters.AddWithValue("z",zona);
        comprobar.Parameters.AddWithValue("r",id);
        comprobar.Parameters.AddWithValue("canje",canjeId);
        comprobar.Parameters.AddWithValue("e",saldo);
        await using var filas=await comprobar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(95m,filas.GetDecimal(0));
        Assert.Equal(1L,filas.GetInt64(1));
        Assert.Equal(5m,filas.GetDecimal(2));
        Assert.Equal(0m,filas.GetDecimal(3));
        Assert.Equal(1L,filas.GetInt64(4));
        Assert.Equal(1L,filas.GetInt64(5));
        Assert.Equal(1L,filas.GetInt64(6));
        Assert.Equal(1L,filas.GetInt64(7));
        Assert.Equal(5m,filas.GetDecimal(8));
    }

    public sealed class IdentidadPrueba(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,Usuario.ToString()),new("permiso","almacen.recepcion.gestionar"),
                new("permiso","almacen.caducidad.tramitar")};
            if(Request.Headers.ContainsKey("X-Revisar-Origen")) claims.Add(new("permiso","almacen.recepcion.origenes.autorizar"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
