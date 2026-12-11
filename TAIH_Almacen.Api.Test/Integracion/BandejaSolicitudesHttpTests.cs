using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CoberturaFlujosPendientesTests
{
    [ConIntegracionSurtimiento]
    public async Task BandejaPaginaPriorizaYRespetaAmbitoAntesDeBuscar()
    {
        await using var f=await Escenario.Crear();
        var normal=await f.Pedir(2);var urgente=await f.Pedir(1,"URGENTE");
        var otraArea=Guid.NewGuid();var ajena=Guid.NewGuid();var nombre="Bandeja-"+Guid.NewGuid().ToString("N");
        await f.Sql($"""
            UPDATE almacen.area_ref SET nombre='{nombre}' WHERE area_id='{f.Area}';
            INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES('{otraArea}','{otraArea.ToString("N")[..20]}','{nombre}','QX');
            INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,prioridad)
                VALUES('{ajena}','{ajena.ToString("N")[..20]}','{otraArea}','QX','{f.Solicitante}','URGENTE');
            """);
        var ruta="/api/solicitudes-insumos?q="+nombre;
        var propia=await f.Eventualmente(ruta,j=>j.GetProperty("solicitudes").GetArrayLength()==2);
        Assert.All(propia.GetProperty("solicitudes").EnumerateArray(),s=>Assert.NotEqual(ajena,s.GetProperty("id").GetGuid()));
        var uno=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync(ruta+"&tamano=1"));
        Assert.True(uno.GetProperty("hayMas").GetBoolean());
        Assert.Equal(urgente.Id,uno.GetProperty("solicitudes")[0].GetProperty("id").GetGuid());
        var dos=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync(ruta+"&tamano=1&pagina=2"));
        Assert.False(dos.GetProperty("hayMas").GetBoolean());
        Assert.Equal(normal.Id,dos.GetProperty("solicitudes")[0].GetProperty("id").GetGuid());
        var spoof=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync(ruta+"&area="+otraArea));
        Assert.Equal(2,spoof.GetProperty("solicitudes").GetArrayLength());
        var detalle=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync($"/api/solicitudes-insumos/{normal.Folio}/seguimiento"));
        Assert.Equal(normal.Id,detalle.GetProperty("solicitudId").GetGuid());
        Assert.Equal(nombre,detalle.GetProperty("area").GetString());
        Assert.False(string.IsNullOrEmpty(detalle.GetProperty("partidas")[0].GetProperty("nombre").GetString()));
        f.Api.DefaultRequestHeaders.Add("X-Seguimiento-Global","1");
        var global=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync(ruta));
        Assert.Equal(3,global.GetProperty("solicitudes").GetArrayLength());
    }

    [ConIntegracionSurtimiento]
    public async Task BandejaFiltraEstadosYRechazaPaginacionInvalidaOSinArea()
    {
        await using var f=await Escenario.Crear();var pedido=await f.Pedir(2);
        await f.Aprobar(pedido,2);
        await f.Eventualmente("/api/solicitudes-insumos?q="+pedido.Folio+"&estado=AUTORIZADA",j=>j.GetProperty("solicitudes").GetArrayLength()==1);
        var sinCoincidencias=await f.Json(HttpStatusCode.OK,await f.Api.GetAsync("/api/solicitudes-insumos?q="+pedido.Folio+"&estado=SOLICITADA"));
        Assert.Empty(sinCoincidencias.GetProperty("solicitudes").EnumerateArray());
        foreach(var q in new[]{"pagina=0","tamano=101","pagina=100001","estado=INVALIDO","q="+new string('x',101)})
            await f.Esperar(HttpStatusCode.BadRequest,await f.Api.GetAsync("/api/solicitudes-insumos?"+q));
        f.Api.DefaultRequestHeaders.Remove("X-Area");
        await f.Esperar(HttpStatusCode.Forbidden,await f.Api.GetAsync("/api/solicitudes-insumos"));
    }
}
