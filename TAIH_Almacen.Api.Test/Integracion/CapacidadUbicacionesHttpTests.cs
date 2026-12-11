using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CoberturaFlujosPendientesTests
{
    [ConIntegracionSurtimiento]
    public async Task Cu02MapaPublicaZonaPerfilCapacidadYOcupacionYProtegeCambiosIncompatibles()
    {
        await using var f=await Escenario.Crear();
        var ruta=$"/api/ubicaciones/{f.Ubicacion}/configuracion";
        await f.Json(HttpStatusCode.OK,await f.Api.PatchAsJsonAsync(ruta,new {zona="PASILLO-A",condicion="AMBIENTE",capacidadMaxima=30,unidadCapacidad="PZA",motivo="Plano validado"}));
        var mapa=await f.Eventualmente("/api/ubicaciones?almacen=CENTRAL",j=>j.EnumerateArray().Any(x=>x.GetProperty("id").GetGuid()==f.Ubicacion && x.GetProperty("zona").GetString()=="PASILLO-A"));
        var zona=mapa.EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==f.Ubicacion);
        Assert.Equal(30m,zona.GetProperty("capacidadMaxima").GetDecimal());
        Assert.Equal(20m,zona.GetProperty("ocupacion").GetDecimal());
        Assert.Equal(10m,zona.GetProperty("capacidadDisponible").GetDecimal());
        Assert.Equal("AMBIENTE",zona.GetProperty("condicion").GetString());
        await f.Esperar(HttpStatusCode.Conflict,await f.Api.PatchAsJsonAsync(ruta,new {zona="A",condicion="AMBIENTE",capacidadMaxima=19,unidadCapacidad="PZA",motivo="No cabe"}));
        await f.Esperar(HttpStatusCode.Conflict,await f.Api.PatchAsJsonAsync(ruta,new {zona="A",condicion="REFRIGERADO",capacidadMaxima=30,unidadCapacidad="PZA",motivo="Incompatible"}));
        await f.Esperar(HttpStatusCode.BadRequest,await f.Api.PatchAsJsonAsync(ruta,new {zona="A",condicion="AMBIENTE",capacidadMaxima=30,motivo="Falta unidad"}));
        Assert.Equal(30m,await f.Numero($"SELECT capacidad_maxima FROM almacen.ubicacion WHERE id='{f.Ubicacion}'"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02AlternativasExcluyenInactivasIncompatiblesYCapacidadInsuficiente()
    {
        await using var f=await Escenario.Crear();
        async Task<Guid> Crear(string perfil,int capacidad)
        {
            var j=await f.Json(HttpStatusCode.Created,await f.Api.PostAsJsonAsync("/api/ubicaciones",new
            {almacen="CENTRAL",clave=Guid.NewGuid().ToString("N")[..25],zona="Z-ALTERNATIVAS",condicion=perfil,capacidadMaxima=capacidad,unidadCapacidad="PZA"}));
            return j.GetProperty("id").GetGuid();
        }
        var apta=await Crear("AMBIENTE",10);var corta=await Crear("AMBIENTE",3);var fria=await Crear("REFRIGERADO",10);var inactiva=await Crear("AMBIENTE",10);
        await f.Json(HttpStatusCode.OK,await f.Api.PatchAsJsonAsync($"/api/ubicaciones/{inactiva}/estado",new {activo=false,motivo="Fuera de servicio"}));
        await f.Eventualmente("/api/ubicaciones",j=>j.EnumerateArray().Any(x=>x.GetProperty("id").GetGuid()==inactiva && !x.GetProperty("activo").GetBoolean()));
        var opciones=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync($"/api/ubicaciones/alternativas?articuloId={f.Articulo}&cantidad=5&excluirId={f.Ubicacion}"));
        var ids=opciones.EnumerateArray().Select(x=>x.GetProperty("id").GetGuid()).ToArray();
        Assert.Contains(apta,ids);foreach(var id in new[]{corta,fria,inactiva,f.Ubicacion}) Assert.DoesNotContain(id,ids);
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02PersistenciaNoPermiteSobrellenarNiMezclarUnidadesOCondiciones()
    {
        await using var f=await Escenario.Crear();
        await f.Json(HttpStatusCode.OK,await f.Api.PatchAsJsonAsync($"/api/ubicaciones/{f.Ubicacion}/configuracion",new {zona="A",condicion="AMBIENTE",capacidadMaxima=25,unidadCapacidad="PZA",motivo="Limite"}));
        var otro=Guid.NewGuid();var frio=Guid.NewGuid();var kilos=Guid.NewGuid();
        await f.Sql($"""
          INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,condicion_almacenamiento)
           SELECT '{otro}','{otro.ToString("N")[..25]}','Otro',id,'PZA','AMBIENTE' FROM almacen.categoria WHERE clave='CURACION';
          INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,condicion_almacenamiento)
           SELECT '{frio}','{frio.ToString("N")[..25]}','Frio',id,'PZA','REFRIGERADO' FROM almacen.categoria WHERE clave='CURACION';
          INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,condicion_almacenamiento)
           SELECT '{kilos}','{kilos.ToString("N")[..25]}','Kilos',id,'KG','AMBIENTE' FROM almacen.categoria WHERE clave='CURACION';
          """);
        await using var escritor=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        async Task Ingresar(Guid articulo,int cantidad)
        {
            await using var cmd=escritor.CreateCommand($"INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES('{articulo}','{f.Ubicacion}',{cantidad})");
            await cmd.ExecuteNonQueryAsync();
        }
        foreach(var articulo in new[]{frio,kilos}) Assert.Equal("P0001",(await Assert.ThrowsAsync<PostgresException>(()=>Ingresar(articulo,1))).SqlState);
        Assert.Equal("P0001",(await Assert.ThrowsAsync<PostgresException>(()=>Ingresar(otro,6))).SqlState);
        await Ingresar(otro,5);
        Assert.Equal(25m,await f.Numero($"SELECT almacen.ocupacion_ubicacion('{f.Ubicacion}')"));
    }

    [ConIntegracionSurtimiento]
    public async Task Cu02DosIngresosConcurrentesNoSuperanLaCapacidad()
    {
        await using var f=await Escenario.Crear();
        var otro=Guid.NewGuid();var existencia=Guid.NewGuid();
        await f.Sql($"""
         UPDATE almacen.existencia SET cantidad=0 WHERE id='{f.Existencia}';
         INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
           SELECT '{otro}','{otro.ToString("N")[..25]}','Otro',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
         INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad) VALUES('{existencia}','{otro}','{f.Ubicacion}',0);
         """);
        await f.Json(HttpStatusCode.OK,await f.Api.PatchAsJsonAsync($"/api/ubicaciones/{f.Ubicacion}/configuracion",new {zona="A",condicion="AMBIENTE",capacidadMaxima=10,unidadCapacidad="PZA",motivo="Limite"}));
        await using var escritor=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!);
        await using var cn=await escritor.OpenConnectionAsync();await using var tx=await cn.BeginTransactionAsync();
        await using var primero=new NpgsqlCommand($"UPDATE almacen.existencia SET cantidad=6 WHERE id='{f.Existencia}'",cn,tx);
        await primero.ExecuteNonQueryAsync();
        await using var segundo=escritor.CreateCommand($"UPDATE almacen.existencia SET cantidad=6 WHERE id='{existencia}'");
        var ingreso=segundo.ExecuteNonQueryAsync();
        await EsperarBloqueo(f,"UPDATE almacen.existencia SET cantidad=6");
        await tx.CommitAsync();
        Assert.Equal("P0001",(await Assert.ThrowsAsync<PostgresException>(async()=>await ingreso)).SqlState);
        Assert.Equal(6m,await f.Numero($"SELECT almacen.ocupacion_ubicacion('{f.Ubicacion}')"));
    }
}
