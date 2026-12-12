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
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class PrestamosEquipoHttpTests
{
    [ConIntegracionSurtimiento]
    public async Task PisoHOSPuedeSolicitarInsumosYConsultarSinDuplicarNiSuplantarArea()
    {
        await using var f=await Escenario.Crear();
        using var piso=f.Servicio("piso-prueba");
        var clave="GASA-"+Guid.NewGuid().ToString("N")[..20];
        await f.Sql($"""
            INSERT INTO almacen.articulo(clave,nombre,categoria_id,unidad_medida)
            SELECT '{clave}','Gasa ficticia HOS',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            """);
        var datos=new {
            borradorId=Guid.NewGuid(),areaSolicitanteId=f.AreaPiso,moduloOrigen="HOS",prioridad="NORMAL",
            partidas=new[]{new {clave,cantidad=1}}
        };
        using var creada=await piso.PostAsJsonAsync("/api/solicitudes-insumos",datos);
        Assert.True(creada.StatusCode==HttpStatusCode.Created,await creada.Content.ReadAsStringAsync());
        var original=await creada.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        using var repetida=await piso.PostAsJsonAsync("/api/solicitudes-insumos",datos);
        Assert.Equal(HttpStatusCode.OK,repetida.StatusCode);
        var segunda=await repetida.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(original.GetProperty("id").GetGuid(),segunda.GetProperty("id").GetGuid());
        await f.Estado(HttpStatusCode.OK,await piso.GetAsync("/api/solicitudes-insumos/"+original.GetProperty("folio").GetString()+"/seguimiento"));
        await f.Estado(HttpStatusCode.Forbidden,await piso.PostAsJsonAsync("/api/solicitudes-insumos",new {
            datos.borradorId,datos.areaSolicitanteId,moduloOrigen="PH",datos.prioridad,datos.partidas
        }));
        await f.Estado(HttpStatusCode.Forbidden,await piso.PostAsJsonAsync("/api/solicitudes-insumos",new {
            datos.borradorId,areaSolicitanteId=f.Area,datos.moduloOrigen,datos.prioridad,datos.partidas
        }));
    }

    [ConIntegracionSurtimiento]
    public async Task ReportesDePisoSiguenOperandoJuntoConPrestamosDeTrabajoSocial()
    {
        await using var f=await Escenario.Crear();
        using var piso=f.Servicio("piso-prueba");using var supervisor=f.Servicio("supervisor-prueba");
        using var ts=f.Servicio("ts-prueba");
        async Task<ReporteMantenimiento> LeerReporte(HttpResponseMessage r,HttpStatusCode estado)
        {
            using(r)
            {
                Assert.True(r.StatusCode==estado,$"{r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
                return (await r.Content.ReadFromJsonAsync<ReporteMantenimiento>())!;
            }
        }
        var falla=new FallaPiso("HOS-"+Guid.NewGuid(),"HAB-PRUEBA","CAMA-PRUEBA","Silla ficticia",null,null,"Rueda de prueba danada","NORMAL",Guid.NewGuid());
        var r=await LeerReporte(await piso.PostAsJsonAsync("/api/reportes-mantenimiento",falla),HttpStatusCode.Created);
        Assert.Equal(r.Folio,(await LeerReporte(await piso.PostAsJsonAsync("/api/reportes-mantenimiento",falla),HttpStatusCode.OK)).Folio);
        var ruta="/api/reportes-mantenimiento/"+r.Folio;
        Assert.Equal("ABIERTO",(await LeerReporte(await piso.GetAsync(ruta),HttpStatusCode.OK)).Estado);
        await f.Estado(HttpStatusCode.Forbidden,await ts.GetAsync(ruta));
        await f.Estado(HttpStatusCode.Forbidden,await piso.PatchAsJsonAsync(ruta+"/resolucion",new {equipoDisponible=true,resolucion="Revision ficticia"}));
        await LeerReporte(await supervisor.PatchAsJsonAsync(ruta+"/resolucion",new {equipoDisponible=true,resolucion="Revision ficticia"}),HttpStatusCode.OK);
        Assert.Equal("CERRADO",(await LeerReporte(await piso.GetAsync(ruta),HttpStatusCode.OK)).Estado);
    }

    [ConIntegracionSurtimiento]
    public async Task CuentaServicioConSubTextoYRolesInstitucionalesCompletanPrestamoYConservanFrontend()
    {
        await using var f=await Escenario.Crear();
        using var ts=f.Servicio("ts-prueba");using var supervisor=f.Servicio("supervisor-prueba");
        using var almacenista=f.Servicio("almacenista-prueba");
        var datos=f.Solicitud();
        var s=await f.Leer(HttpStatusCode.Created,await ts.PostAsJsonAsync(Ruta,datos));
        Assert.Equal(f.Solicitante,await f.Valor($"SELECT solicitado_por FROM almacen.solicitud_equipo WHERE id='{s.SolicitudId}'"));
        var ruta=Ruta+"/"+s.FolioSolicitud;
        await f.Leer(HttpStatusCode.OK,await ts.GetAsync(ruta));
        var aprobacion=new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Aprobado por supervisor",[new(f.Clave,1)]);
        await f.Estado(HttpStatusCode.Forbidden,await ts.PatchAsJsonAsync(ruta+"/evaluacion",aprobacion));
        await f.Estado(HttpStatusCode.Forbidden,await almacenista.PatchAsJsonAsync(ruta+"/evaluacion",aprobacion));
        s=await f.Leer(HttpStatusCode.OK,await supervisor.PatchAsJsonAsync(ruta+"/evaluacion",aprobacion));
        var entrega=new EntregaEquipo(Guid.NewGuid(),[s.Reservas.Single().EquipoId],new("Receptor ficticio","PACIENTE"),DateTimeOffset.UtcNow.AddDays(7));
        s=await f.Leer(HttpStatusCode.OK,await almacenista.PostAsJsonAsync(ruta+"/entregas",entrega));
        Assert.Equal("ENTREGADO",s.Estado);
        var devolucion=new DevolucionEquipo(Guid.NewGuid(),[new(s.Equipos.Single().EquipoId,f.Zona,"BUENA","Prueba integrada")]);
        await f.Leer(HttpStatusCode.OK,await almacenista.PostAsJsonAsync(ruta+"/devoluciones",devolucion));
        Assert.Equal("DEVUELTO",(await f.Leer(HttpStatusCode.OK,await ts.GetAsync(ruta))).Estado);
        await f.Estado(HttpStatusCode.OK,await f.Ts.GetAsync("/"));
    }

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
        public Guid AreaQuirofano { get; } = Guid.NewGuid();
        public Guid AreaPiso {get;}=Guid.NewGuid();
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
                    ["Inventario:UnidadMedica"]="UNIDAD-PRUEBA",
                    ["Seguridad:CuentasServicio:qx-prueba:Modulo"]="QX",
                    ["Seguridad:CuentasServicio:qx-prueba:AreaId"]=AreaQuirofano.ToString(),
                    ["Seguridad:CuentasServicio:qx-prueba:SolicitanteId"]=Guid.NewGuid().ToString(),
                    ["Seguridad:CuentasServicio:qx-prueba:Permisos:0"]="almacen.solicitudes.crear",
                    ["Seguridad:CuentasServicio:qx-prueba:Permisos:1"]="almacen.solicitudes.seguimiento",
                    ["Seguridad:CuentasServicio:qx-prueba:Permisos:2"]="almacen.catalogo.leer",
                    ["Seguridad:CuentasServicio:ts-prueba:Modulo"]="TS",
                    ["Seguridad:CuentasServicio:ts-prueba:ModuloOrigen"]="TS",
                    ["Seguridad:CuentasServicio:ts-prueba:AreaId"]=Area.ToString(),
                    ["Seguridad:CuentasServicio:ts-prueba:SolicitanteId"]=Solicitante.ToString(),
                    ["Seguridad:CuentasServicio:ts-prueba:Permisos:0"]="almacen.equipos.solicitar",
                    ["Seguridad:CuentasServicio:ts-prueba:Permisos:1"]="almacen.equipos.seguimiento",
                    ["Seguridad:CuentasServicio:piso-prueba:Modulo"]="HOS",
                    ["Seguridad:CuentasServicio:piso-prueba:ModuloOrigen"]="HOS",
                    ["Seguridad:CuentasServicio:piso-prueba:AreaId"]=AreaPiso.ToString(),
                    ["Seguridad:CuentasServicio:piso-prueba:SolicitanteId"]=Guid.NewGuid().ToString(),
                    ["Seguridad:CuentasServicio:piso-prueba:Permisos:0"]="almacen.mantenimiento.crear",
                    ["Seguridad:CuentasServicio:piso-prueba:Permisos:1"]="almacen.mantenimiento.consultar",
                    ["Seguridad:CuentasServicio:piso-prueba:Permisos:2"]="almacen.solicitudes.crear",
                    ["Seguridad:CuentasServicio:piso-prueba:Permisos:3"]="almacen.solicitudes.seguimiento",
                    ["Seguridad:CuentasServicio:piso-prueba:Permisos:4"]="almacen.catalogo.leer"
                }));
                h.ConfigureServices(s=>s.AddAuthentication(o=>{o.DefaultAuthenticateScheme="Prestamos";o.DefaultChallengeScheme="Prestamos";})
                    .AddScheme<AuthenticationSchemeOptions,Identidad>("Prestamos",_=>{}));
            });
            Ts=app.CreateClient();Almacen=app.CreateClient();
            Ts.DefaultRequestHeaders.Add("X-Actor",Solicitante.ToString());Ts.DefaultRequestHeaders.Add("X-Area",Area.ToString());
            Almacen.DefaultRequestHeaders.Add("X-Actor",Guid.NewGuid().ToString());Almacen.DefaultRequestHeaders.Add("X-Almacen","1");
        }
        public HttpClient Servicio(string id)
        {
            var cliente=app.CreateClient();cliente.DefaultRequestHeaders.Add("X-Servicio",id);return cliente;
        }
        public static async Task<Escenario> Crear(int piezas=2)
        {
            var f=new Escenario();
            await f.Sql($"""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES('{f.Area}','{f.Area.ToString("N")[..20]}','Trabajo Social prueba','TS');
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES('{f.AreaPiso}','{f.AreaPiso.ToString("N")[..20]}','Piso prueba','HOS');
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
            if(Request.Headers.TryGetValue("X-Servicio",out var servicio))
            {
                claims=[new("iss","hospital-seguridad")];
                if(servicio=="ts-prueba")
                    claims.AddRange([new("sub","ts-prueba"),new("client_id","ts-prueba"),new("rol","SERVICIO"),new("modulo","TS")]);
                else if(servicio=="qx-prueba")
                    claims.AddRange([new("sub","qx-prueba"),new("client_id","qx-prueba"),new("rol","SERVICIO"),new("modulo","QX")]);
                else if(servicio=="piso-prueba")
                    claims.AddRange([new("sub","piso-prueba"),new("client_id","piso-prueba"),new("rol","SERVICIO"),new("modulo","HOS")]);
                else
                    claims.AddRange([new("sub","88888888-8888-4888-8888-888888888888"),new("modulo","ALM"),
                        new("rol",servicio=="supervisor-prueba"?"ALM_SUPERVISOR_ALMACEN":"ALM_ALMACENISTA")]);
            }
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name,"sub","rol")),Scheme.Name)));
        }
    }
}
