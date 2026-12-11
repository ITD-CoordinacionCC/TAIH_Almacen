using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class PrestamosEquipoHttpTests
{
    [ConIntegracionSurtimiento]
    public async Task BandejaDePrestamosPaginaYNoFiltraSolicitudesDeOtrasAreas()
    {
        await using var f=await Escenario.Crear();await using var otra=await Escenario.Crear();
        var referencia="TS-BANDEJA-"+Guid.NewGuid().ToString("N");
        var uno=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud() with {FolioReferencia=referencia+"-1",FechaRequerida=DateTimeOffset.UtcNow.AddDays(1)}));
        var dos=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud() with {FolioReferencia=referencia+"-2",FechaRequerida=DateTimeOffset.UtcNow.AddDays(2)}));
        var ajena=await otra.Leer(HttpStatusCode.Created,await otra.Ts.PostAsJsonAsync(Ruta,otra.Solicitud() with {FolioReferencia=referencia+"-AJENA"}));
        using var propiaRespuesta=await f.Ts.GetAsync(Ruta+"?q="+referencia);
        Assert.Equal(HttpStatusCode.OK,propiaRespuesta.StatusCode);
        var contenido=await propiaRespuesta.Content.ReadAsStringAsync();
        var propia=JsonSerializer.Deserialize<BandejaEquipos>(contenido,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(2,propia.Solicitudes.Count);Assert.DoesNotContain(propia.Solicitudes,s=>s.FolioSolicitud==ajena.FolioSolicitud);
        Assert.DoesNotContain("pacienteUuid",contenido);Assert.DoesNotContain("receptorPrevisto",contenido);
        var pagina1=(await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?q="+referencia+"&tamano=1"))!;
        var pagina2=(await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?q="+referencia+"&tamano=1&pagina=2"))!;
        Assert.True(pagina1.HayMas);Assert.False(pagina2.HayMas);
        Assert.Equal(uno.FolioSolicitud,pagina1.Solicitudes.Single().FolioSolicitud);
        Assert.Equal(dos.FolioSolicitud,pagina2.Solicitudes.Single().FolioSolicitud);
        var global=(await f.Almacen.GetFromJsonAsync<BandejaEquipos>(Ruta+"?q="+referencia))!;
        Assert.Equal(3,global.Solicitudes.Count);
        await f.Estado(HttpStatusCode.NotFound,await f.Ts.GetAsync(Ruta+"/"+ajena.FolioSolicitud));
        foreach(var query in new[]{"pagina=0","tamano=101","estado=INVALIDO","q="+new string('x',101)})
            await f.Estado(HttpStatusCode.BadRequest,await f.Ts.GetAsync(Ruta+"?"+query));
    }

    [ConIntegracionSurtimiento]
    public async Task BandejaConservaEstadosParcialesYDetectaVencimientosSinConfundirPendientes()
    {
        await using var f=await Escenario.Crear();
        var s=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud(2)));
        Assert.NotNull(s.ReceptorPrevisto);Assert.Equal("Persona ficticia",s.ReceptorPrevisto.Nombre);
        Assert.Equal("Silla de ruedas ficticia",s.Partidas.Single().Nombre);
        var ruta=Ruta+"/"+s.FolioSolicitud;
        async Task<ResumenPrestamo> Resumen()
        {
            var b=(await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?estado=TODAS&q="+s.FolioReferencia))!;
            return b.Solicitudes.Single();
        }
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Apoyo completo",[new(f.Clave,2)])));
        var entrega=new EntregaEquipo(Guid.NewGuid(),[s.Reservas[0].EquipoId],new("Receptor real ficticio","HIJO"),DateTimeOffset.UtcNow.AddDays(2));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega));
        Assert.Equal("Receptor real ficticio",s.Equipos.Single().ReceptorReal!.Nombre);
        var parcial=await Resumen();Assert.Equal(s.Estado,parcial.Estado);Assert.Equal(1,parcial.PendienteEntrega);Assert.Equal(1,parcial.PendienteDevolucion);
        await f.Sql($"UPDATE almacen.asignacion_equipo SET fecha_prevista_devolucion=now()-interval '1 day' WHERE solicitud_equipo_id='{s.SolicitudId}'");
        var vencidas=(await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?estado=VENCIDOS&q="+s.FolioReferencia))!;
        Assert.True(vencidas.Solicitudes.Single().Vencido);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",new DevolucionEquipo(Guid.NewGuid(),[new(entrega.Equipos.Single(),f.Zona,"BUENA","Primera devolucion")])));
        Assert.Equal("DEVUELTO_PARCIAL",(await Resumen()).Estado);
        Assert.Empty((await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?estado=EN_PRESTAMO&q="+s.FolioReferencia))!.Solicitudes);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",entrega with {OperacionId=Guid.NewGuid(),Equipos=[s.Reservas.Single().EquipoId]}));
        var ultima=s.Equipos.Single(x=>x.DevueltoEn is null);
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",new DevolucionEquipo(Guid.NewGuid(),[new(ultima.EquipoId,f.Zona,"DANADA","Ultima devolucion")])));
        Assert.Equal("DEVUELTO",(await Resumen()).Estado);
        Assert.Empty((await f.Ts.GetFromJsonAsync<BandejaEquipos>(Ruta+"?q="+s.FolioReferencia))!.Solicitudes);
    }

    [ConIntegracionSurtimiento]
    public async Task CapacidadesYUbicacionesRespetanRolesDeTrabajoSocialYAlmacen()
    {
        await using var f=await Escenario.Crear();
        using var ts=f.Servicio("ts-prueba");using var supervisor=f.Servicio("supervisor-prueba");using var almacenista=f.Servicio("almacenista-prueba");
        var c=(await ts.GetFromJsonAsync<JsonElement>(Ruta+"/capacidades"));
        Assert.True(c.GetProperty("consultar").GetBoolean());
        foreach(var permiso in new[]{"autorizar","entregar","devolver","cancelar"})Assert.False(c.GetProperty(permiso).GetBoolean());
        var jefe=await supervisor.GetFromJsonAsync<JsonElement>(Ruta+"/capacidades");
        Assert.True(jefe.GetProperty("autorizar").GetBoolean());Assert.False(jefe.GetProperty("entregar").GetBoolean());
        await f.Estado(HttpStatusCode.Forbidden,await ts.GetAsync(Ruta+"/ubicaciones-devolucion"));
        var inactiva=Guid.NewGuid();var sub=Guid.NewGuid();
        await f.Sql($"""
            INSERT INTO almacen.ubicacion(id,clave,almacen,activo) VALUES('{inactiva}','{inactiva.ToString("N")[..20]}','CENTRAL',false),('{sub}','{sub.ToString("N")[..20]}','SUBALMACEN',true);
            """);
        var ubicaciones=(await almacenista.GetFromJsonAsync<UbicacionRetorno[]>(Ruta+"/ubicaciones-devolucion"))!;
        Assert.Contains(ubicaciones,u=>u.Id==f.Zona);Assert.DoesNotContain(ubicaciones,u=>u.Id==inactiva||u.Id==sub);
    }
}
