using System.Net;
using System.Net.Http.Json;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class PrestamosEquipoHttpTests
{
    private static async Task<T> RevisionLeer<T>(HttpResponseMessage respuesta)
    {
        using(respuesta)
        {
            Assert.True(respuesta.IsSuccessStatusCode,$"{respuesta.StatusCode}: {await respuesta.Content.ReadAsStringAsync()}");
            return (await respuesta.Content.ReadFromJsonAsync<T>())!;
        }
    }
    private static async Task<SeguimientoEquipo> PrestamoDevuelto(Escenario f,int cantidad=1)
    {
        var s=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud(cantidad)));
        var ruta=Ruta+"/"+s.FolioSolicitud;
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(ruta+"/evaluacion",new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Prueba revision",[new(f.Clave,cantidad)])));
        s=await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/entregas",new EntregaEquipo(Guid.NewGuid(),s.Reservas.Select(x=>x.EquipoId).ToArray(),new("Familiar ficticio","HIJA"),DateTimeOffset.UtcNow.AddDays(2))));
        return await f.Leer(HttpStatusCode.OK,await f.Almacen.PostAsJsonAsync(ruta+"/devoluciones",new DevolucionEquipo(Guid.NewGuid(),s.Equipos.Select(x=>new PiezaDevuelta(x.EquipoId,f.Zona,"BUENA","Retorno de prueba")).ToArray())));
    }

    [ConIntegracionSurtimiento]
    public async Task DictamenConservaBloqueoHastaReparacionYPermiteUnNuevoPrestamoSinDuplicarAuditoria()
    {
        await using var f=await Escenario.Crear(1);using var supervisor=f.Servicio("supervisor-prueba");
        var s=await PrestamoDevuelto(f);var pieza=s.Equipos.Single();
        var pendientes=await RevisionLeer<EquipoPendienteRevision[]>(await supervisor.GetAsync("/api/revisiones-equipo"));
        var pendiente=Assert.Single(pendientes,x=>x.EquipoId==pieza.EquipoId);
        var ruta="/api/revisiones-equipo/"+pieza.EquipoId;
        var mantenimiento=new DictamenEquipo(Guid.NewGuid(),pendiente.Version,"REQUIERE_MANTENIMIENTO","Dictamen tecnico: requiere cambiar una rueda");
        var r=await RevisionLeer<ResultadoRevisionEquipo>(await supervisor.PostAsJsonAsync(ruta,mantenimiento));
        Assert.True(r.BloqueadoRevision);Assert.Equal("EN_MANTENIMIENTO",r.EstadoOperativo);
        Assert.Equal(r,await RevisionLeer<ResultadoRevisionEquipo>(await supervisor.PostAsJsonAsync(ruta,mantenimiento)));
        Assert.Equal(0L,await f.Valor($"SELECT count(*) FROM almacen.v_equipo_disponible WHERE id='{pieza.EquipoId}'"));
        await f.Estado(HttpStatusCode.Conflict,await supervisor.PostAsJsonAsync(ruta,mantenimiento with {Motivo="Otro motivo"}));
        var reparada=new DictamenEquipo(Guid.NewGuid(),r.Version,"APTO","Dictamen tecnico: reparacion y prueba funcional completas");
        r=await RevisionLeer<ResultadoRevisionEquipo>(await supervisor.PostAsJsonAsync(ruta,reparada));
        Assert.False(r.BloqueadoRevision);Assert.Equal("DISPONIBLE",r.EstadoOperativo);
        Assert.Equal(1L,await f.Valor($"SELECT count(*) FROM almacen.v_equipo_disponible WHERE id='{pieza.EquipoId}'"));
        Assert.DoesNotContain(await RevisionLeer<EquipoPendienteRevision[]>(await supervisor.GetAsync("/api/revisiones-equipo")),x=>x.EquipoId==pieza.EquipoId);
        var nueva=await f.Leer(HttpStatusCode.Created,await f.Ts.PostAsJsonAsync(Ruta,f.Solicitud()));
        nueva=await f.Leer(HttpStatusCode.OK,await f.Almacen.PatchAsJsonAsync(Ruta+"/"+nueva.FolioSolicitud+"/evaluacion",new EvaluacionEquipo(Guid.NewGuid(),"APROBAR","Nuevo prestamo",[new(f.Clave,1)])));
        Assert.Equal(pieza.EquipoId,nueva.Reservas.Single().EquipoId);
        Assert.Equal(r,await RevisionLeer<ResultadoRevisionEquipo>(await supervisor.PostAsJsonAsync(ruta,reparada)));
        Assert.Equal("RESERVADO",await f.Valor($"SELECT estado_custodia FROM almacen.equipo_hospitalario WHERE id='{pieza.EquipoId}'"));
        Assert.Equal(2L,await f.Valor($"SELECT count(*) FROM almacen.revision_equipo_devuelto WHERE equipo_id='{pieza.EquipoId}'"));
        Assert.Equal(2L,await f.Valor($"SELECT count(*) FROM almacen.bitacora WHERE entidad_id='{pieza.EquipoId}' AND accion='REVISION_EQUIPO_DEVUELTO'"));
        Assert.Equal(2L,await f.Valor($"SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id='{pieza.EquipoId}' AND tipo_evento='almacen.equipo.estado_actualizado'"));
        Assert.Equal(false,await f.Valor("SELECT has_table_privilege('almacen_escritor','almacen.revision_equipo_devuelto','UPDATE')"));
    }

    [ConIntegracionSurtimiento]
    public async Task RevisionesConcurrentesExigenLaVersionActualYNoLiberanPiezasActivasOInactivas()
    {
        await using var f=await Escenario.Crear(1);using var supervisor=f.Servicio("supervisor-prueba");
        var s=await PrestamoDevuelto(f);var pieza=s.Equipos.Single();var ruta="/api/revisiones-equipo/"+pieza.EquipoId;
        var version=Convert.ToInt32(await f.Valor($"SELECT version FROM almacen.equipo_hospitalario WHERE id='{pieza.EquipoId}'"));
        var d=new DictamenEquipo(Guid.NewGuid(),version,"APTO","Revision funcional de prueba");
        await f.Sql($"UPDATE almacen.articulo SET activo=false WHERE id='{f.Articulo}'");
        await f.Estado(HttpStatusCode.Conflict,await supervisor.PostAsJsonAsync(ruta,d));
        Assert.Equal(true,await f.Valor($"SELECT bloqueado_revision FROM almacen.equipo_hospitalario WHERE id='{pieza.EquipoId}'"));
        await f.Sql($"UPDATE almacen.articulo SET activo=true WHERE id='{f.Articulo}'");
        var respuestas=await Task.WhenAll(supervisor.PostAsJsonAsync(ruta,d),supervisor.PostAsJsonAsync(ruta,d with {OperacionId=Guid.NewGuid()}));
        Assert.Single(respuestas,x=>x.StatusCode==HttpStatusCode.OK);Assert.Single(respuestas,x=>x.StatusCode==HttpStatusCode.Conflict);
        foreach(var respuesta in respuestas)respuesta.Dispose();
        Assert.Equal(1L,await f.Valor($"SELECT count(*) FROM almacen.revision_equipo_devuelto WHERE equipo_id='{pieza.EquipoId}'"));
        await f.Estado(HttpStatusCode.Conflict,await supervisor.PostAsJsonAsync(ruta,d with {OperacionId=Guid.NewGuid(),Version=version+1}));
    }

    [ConIntegracionSurtimiento]
    public async Task SoloSupervisorConPermisoRegistraDictamenYNoSeRevisaUnEquipoSinDevolucion()
    {
        await using var f=await Escenario.Crear(1);using var supervisor=f.Servicio("supervisor-prueba");using var almacenista=f.Servicio("almacenista-prueba");
        var id=(Guid)(await f.Valor($"SELECT id FROM almacen.equipo_hospitalario WHERE articulo_id='{f.Articulo}'"))!;
        var ruta="/api/revisiones-equipo/"+id;var d=new DictamenEquipo(Guid.NewGuid(),1,"APTO","Prueba de permisos");
        await f.Estado(HttpStatusCode.Forbidden,await f.Ts.GetAsync("/api/revisiones-equipo"));
        await f.Estado(HttpStatusCode.Forbidden,await almacenista.PostAsJsonAsync(ruta,d));
        await f.Estado(HttpStatusCode.Conflict,await supervisor.PostAsJsonAsync(ruta,d));
        await f.Estado(HttpStatusCode.BadRequest,await supervisor.PostAsJsonAsync(ruta,d with {Motivo=" "}));
        await f.Estado(HttpStatusCode.BadRequest,await supervisor.PostAsJsonAsync(ruta,d with {Decision="LIBERAR"}));
        await f.Estado(HttpStatusCode.BadRequest,await supervisor.PostAsJsonAsync(ruta,d with {OperacionId=Guid.Empty}));
        Assert.Equal(0L,await f.Valor($"SELECT count(*) FROM almacen.revision_equipo_devuelto WHERE equipo_id='{id}'"));
    }
}
