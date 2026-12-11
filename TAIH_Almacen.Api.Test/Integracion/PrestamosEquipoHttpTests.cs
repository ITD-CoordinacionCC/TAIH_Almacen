using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class PrestamosEquipoHttpTests
{
    [ConIntegracionSurtimiento]
    public async Task PrestamoParcialSeCompletaYDevuelveSinDuplicarNiLiberarSinRevision()
    {
        await using var f=await Escenario.Crear();
        var datos=f.Solicitud(2);
        var s=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,datos));
        var ruta=Ruta+"/"+s.FolioSolicitud;
        Assert.Equal(s.SolicitudId,(await f.Leer(HttpStatusCode.OK,await f.Ts.PostAsJsonAsync(Ruta,datos))).SolicitudId);
        await f.Estado(HttpStatusCode.Conflict,await f.Ts.PostAsJsonAsync(Ruta,datos with {PacienteUuid=Guid.NewGuid()}));
        var eval=new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Una pieza inicial",[new(f.Clave,1)]);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",eval));
        Assert.Single(s.Reservas);
        Assert.Equal(1,(await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",eval))).Partidas[0].Autorizada);
        var entrega=new EntregaEquipo(Guid.NewGuid(),[s.Reservas[0].EquipoId],new("Familiar ficticio","HIJA"),DateTimeOffset.UtcNow.AddDays(10));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega));
        Assert.Equal("ENTREGADO_PARCIAL",s.Estado);
        Assert.Single((await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega))).Equipos);
        await f.Estado(HttpStatusCode.Conflict,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega with {FechaPrevistaDevolucion=entrega.FechaPrevistaDevolucion.AddDays(1)}));
        await f.Estado(HttpStatusCode.Conflict,await f.Ts.PostAsJsonAsync(ruta+"/cancelacion",new CancelacionEquipo(Guid.NewGuid(),"Ya entregada")));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Completar apoyo",[new(f.Clave,2)])));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega with {OperacionId=Guid.NewGuid(),Equipos=[s.Reservas.Single().EquipoId]}));
        Assert.Equal("ENTREGADO",s.Estado);Assert.Equal(0,s.Partidas[0].Pendiente);
        var devolucion=new DevolucionEquipo(Guid.NewGuid(),[new(s.Equipos[0].EquipoId,f.Zona,"BUENA","Pendiente revision tecnica")]);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",devolucion));
        Assert.Equal("DEVUELTO_PARCIAL",s.Estado);
        Assert.Equal(1,(await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",devolucion))).Partidas[0].Devuelta);
        var segunda=s.Equipos.Single(e=>e.DevueltoEn is null);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",new DevolucionEquipo(Guid.NewGuid(),[new(segunda.EquipoId,f.Zona,"DANADA","Rueda danada")])));
        Assert.Equal("DEVUELTO",s.Estado);
        var final=await f.Leer(HttpStatusCode.OK,await f.Ts.GetAsync(ruta));
        Assert.Equal(2,final.Partidas[0].Devuelta);
        Assert.Equal(2L,await f.Valor($"SELECT count(*) FROM almacen.equipo_hospitalario WHERE articulo_id='{f.Articulo}' AND bloqueado_revision AND estado_custodia='ALMACEN'"));
        Assert.Equal(0L,await f.Valor($"SELECT count(*) FROM almacen.v_equipo_disponible WHERE articulo_id='{f.Articulo}'"));
        Assert.Equal(2L,await f.Valor($"SELECT count(*) FROM almacen.asignacion_equipo WHERE solicitud_equipo_id='{s.SolicitudId}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task AreaYPermisosProtegenLosDatosYLaSeparacionDeFunciones()
    {
        await using var f=await Escenario.Crear();
        var s=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud()));var ruta=Ruta+"/"+s.FolioSolicitud;
        var datos=new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Probar permisos",[new(f.Clave,1)]);
        await f.Estado(HttpStatusCode.Forbidden,await f.Ts.PatchAsJsonAsync(ruta+"/evaluacion",datos));
        f.Almacen.DefaultRequestHeaders.Remove("X-Actor");f.Almacen.DefaultRequestHeaders.Add("X-Actor",f.Solicitante.ToString());
        await f.Estado(HttpStatusCode.Conflict,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",datos));
        f.Ts.DefaultRequestHeaders.Remove("X-Area");f.Ts.DefaultRequestHeaders.Add("X-Area",Guid.NewGuid().ToString());
        await f.Estado(HttpStatusCode.NotFound,await f.Ts.GetAsync(ruta));
        await f.Estado(HttpStatusCode.NotFound,await f.Ts.PostAsJsonAsync(ruta+"/cancelacion",new CancelacionEquipo(Guid.NewGuid(),"Ajena")));
        await f.Estado(HttpStatusCode.UnprocessableEntity,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud()));
    }

    [ConIntegracionSurtimiento]
    public async Task DosSolicitudesConcurrentesNoReservanLaMismaPiezaYCancelarLaLibera()
    {
        await using var f=await Escenario.Crear(1);
        var una=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud()));
        var dos=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud()));
        var aprobar=new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Disponible",[new(f.Clave,1)]);
        var respuestas=await Task.WhenAll(f.Almacen.PatchAsJsonAsync(Ruta+"/"+una.FolioSolicitud+"/evaluacion",aprobar),
            f.Almacen.PatchAsJsonAsync(Ruta+"/"+dos.FolioSolicitud+"/evaluacion",aprobar with {OperacionId=Guid.NewGuid()}));
        Assert.Single(respuestas,r=>r.StatusCode==HttpStatusCode.OK);
        Assert.Single(respuestas,r=>r.StatusCode==HttpStatusCode.Conflict);
        var ganadora=await f.Leer(HttpStatusCode.OK,respuestas.Single(r=>r.IsSuccessStatusCode));
        var cancelacion=new CancelacionEquipo(Guid.NewGuid(),"Apoyo ya no requerido");
        var ruta=Ruta+"/"+ganadora.FolioSolicitud;
        Assert.Equal("CANCELADO",(await f.Leer(HttpStatusCode.OK,await f.Ts.PostAsJsonAsync(ruta+"/cancelacion",cancelacion))).Estado);
        await f.Leer(HttpStatusCode.OK,await f.Ts.PostAsJsonAsync(ruta+"/cancelacion",cancelacion));
        Assert.Equal(1L,await f.Valor($"SELECT count(*) FROM almacen.v_equipo_disponible WHERE articulo_id='{f.Articulo}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task RechazoValidacionYReintentoConcurrenteNoGeneranSolicitudesDuplicadas()
    {
        await using var f=await Escenario.Crear();
        var datos=f.Solicitud();
        var rs=await Task.WhenAll(f.Ts.PostAsJsonAsync(Ruta,datos),f.Ts.PostAsJsonAsync(Ruta,datos));
        Assert.Single(rs,r=>r.StatusCode==HttpStatusCode.Created);Assert.Single(rs,r=>r.StatusCode==HttpStatusCode.OK);
        var s=await f.Leer(HttpStatusCode.Created,rs.Single(r=>r.StatusCode==HttpStatusCode.Created));
        var ruta=Ruta+"/"+s.FolioSolicitud;
        var rechazo=new EvaluacionEquipo(Guid.NewGuid(),"RECHAZAR","Fuera del alcance del apoyo",[]);
        Assert.Equal("RECHAZADO",(await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",rechazo))).Estado);
        await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",rechazo));
        await f.Estado(HttpStatusCode.BadRequest,await f.Ts.PostAsJsonAsync(Ruta,datos with {Partidas=[new(f.Clave,0)]}));
        await f.Estado(HttpStatusCode.UnprocessableEntity,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud() with {Partidas=[new("INEXISTENTE",1)]}));
        Assert.Equal(1L,await f.Valor($"SELECT count(*) FROM almacen.solicitud_equipo WHERE area_id='{f.Area}'"));
    }

    private const string Ruta="/api/solicitudes-equipo";
    [ConIntegracionSurtimiento]
    public async Task EntregaAjenaYDevolucionInvalidaNoDejanCambiosParciales()
    {
        await using var f=await Escenario.Crear();
        var s=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud(2)));
        var ruta=Ruta+"/"+s.FolioSolicitud;
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Dos piezas",[new(f.Clave,2)])));
        var piezas=s.Reservas.Select(e=>e.EquipoId).Order().ToArray();
        var entrega=new EntregaEquipo(Guid.NewGuid(),[piezas[0],Guid.NewGuid()],new("Prueba","PACIENTE"),DateTimeOffset.UtcNow.AddDays(5));
        await f.Estado(HttpStatusCode.Conflict,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega));
        s=await f.Leer(HttpStatusCode.OK,await f.Ts.GetAsync(ruta));Assert.Empty(s.Equipos);Assert.Equal(2,s.Reservas.Count);
        await f.Estado(HttpStatusCode.Forbidden,await f.Ts.PostAsJsonAsync(ruta+"/entregas",entrega));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega with {Equipos=piezas}));
        var mala=new DevolucionEquipo(Guid.NewGuid(),[new(piezas[0],f.Zona,"BUENA","Primera"),new(piezas[1],Guid.NewGuid(),"BUENA","Ubicacion inexistente")]);
        await f.Estado(HttpStatusCode.Conflict,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",mala));
        s=await f.Leer(HttpStatusCode.OK,await f.Ts.GetAsync(ruta));Assert.Equal(0,s.Partidas[0].Devuelta);
        Assert.All(s.Equipos,p=>Assert.Null(p.DevueltoEn));
        await f.Estado(HttpStatusCode.Conflict,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega with {OperacionId=Guid.NewGuid(),Equipos=[piezas[0]]}));
    }

    private sealed class Escenario : IAsyncDisposable
    {
        public Guid Area {get;}=Guid.NewGuid();public Guid Solicitante {get;}=Guid.NewGuid();
        public Guid Articulo {get;}=Guid.NewGuid();public Guid Zona {get;}=Guid.NewGuid();
        public string Clave=>"SILLA-"+Articulo.ToString("N")[..20];
        private readonly NpgsqlDataSource db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        private readonly WebApplicationFactory<Program> app;
        public HttpClient Ts {get;} public HttpClient Almacen {get;}
        private Escenario()
        {
            app=new WebApplicationFactory<Program>().WithWebHostBuilder(h=>
            {
                h.ConfigureAppConfiguration((_,c)=>c.AddInMemoryCollection(new Dictionary<string,string?>
                {
                    ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                    ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR"),
                    ["Inventario:UnidadMedica"]="UNIDAD-PRUEBA"
                }));
                h.ConfigureServices(s=>s.AddAuthentication(o=>{o.DefaultAuthenticateScheme="Prestamos";o.DefaultChallengeScheme="Prestamos";})
                    .AddScheme<AuthenticationSchemeOptions,Identidad>("Prestamos",_=>{}));
            });
            Ts=app.CreateClient();Almacen=app.CreateClient();
            Ts.DefaultRequestHeaders.Add("X-Actor",Solicitante.ToString());Ts.DefaultRequestHeaders.Add("X-Area",Area.ToString());
            Almacen.DefaultRequestHeaders.Add("X-Actor",Guid.NewGuid().ToString());Almacen.DefaultRequestHeaders.Add("X-Almacen","1");
        }
        public static async Task<Escenario> Crear(int piezas=2)
        {
            var f=new Escenario();
            await f.Sql($"""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES('{f.Area}','{f.Area.ToString("N")[..20]}','Trabajo Social prueba','TS');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
                  SELECT '{f.Articulo}','{f.Clave}','Silla de ruedas ficticia',id,'PZA','EQUIPO' FROM almacen.categoria WHERE clave='EQUIPO';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES('{f.Zona}','{f.Zona.ToString("N")[..20]}','CENTRAL');
                INSERT INTO almacen.equipo_hospitalario(articulo_id,numero_inventario,ubicacion_id)
                  SELECT '{f.Articulo}','INV-PRUEBA-'||gen_random_uuid(),'{f.Zona}' FROM generate_series(1,{piezas});
                """);return f;
        }
        public SolicitudEquipo Solicitud(int cantidad=1)=>new("TS-"+Guid.NewGuid(),Guid.NewGuid(),DateTimeOffset.UtcNow.AddDays(2),
            new(Guid.NewGuid(),"INDICACION-FICTICIA"),new("Persona ficticia","HIJA"),[new(Clave,cantidad)]);
        public async Task Sql(string sql) {await using var q=db.CreateCommand(sql);await q.ExecuteNonQueryAsync();}
        public async Task<object?> Valor(string sql) {await using var q=db.CreateCommand(sql);return await q.ExecuteScalarAsync();}
        public async Task Estado(HttpStatusCode esperado,HttpResponseMessage r)
        {using(r)Assert.True(r.StatusCode==esperado,$"Esperado {esperado}; recibido {r.StatusCode}: {await r.Content.ReadAsStringAsync()}");}
        public async Task<SeguimientoEquipo> Leer(HttpStatusCode esperado,HttpResponseMessage r)
        {
            using(r)
            { Assert.True(r.StatusCode==esperado,$"Esperado {esperado}; recibido {r.StatusCode}: {await r.Content.ReadAsStringAsync()}");return (await r.Content.ReadFromJsonAsync<SeguimientoEquipo>())!; }
        }
        public async ValueTask DisposeAsync() {Ts.Dispose();Almacen.Dispose();await app.DisposeAsync();await db.DisposeAsync();}
    }
    public sealed class Identidad(IOptionsMonitor<AuthenticationSchemeOptions> o,ILoggerFactory l,UrlEncoder e) : AuthenticationHandler<AuthenticationSchemeOptions>(o,l,e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var permisos=Request.Headers.ContainsKey("X-Almacen")
                ? new[]{"autorizar","entregar","devolver","cancelar","seguimiento.global"}
                : new[]{"solicitar","seguimiento","cancelar"};
            var claims=permisos.Select(p=>new Claim("permiso","almacen.equipos."+p)).ToList();
            claims.Add(new("sub",Request.Headers["X-Actor"].ToString()));claims.Add(new("area_id",Request.Headers["X-Area"].ToString()));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
