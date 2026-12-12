using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class PrestamosEquipoHttpTests
{
    [ConIntegracionSurtimiento]
    public async Task QuirofanoSolicitaCincoGasasYConsultaSuComprobante()
    {
        await using var f = await Escenario.Crear();
        using var qx = f.Servicio("qx-prueba");
        using var piso = f.Servicio("piso-prueba");
        using var supervisor = f.Servicio("supervisor-prueba");
        using var almacenista = f.Servicio("almacenista-prueba");
        var existencia = Guid.NewGuid();
        var clave = "GASA-QX-" + existencia.ToString("N")[..16];
        await f.Sql($"""
            INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo)
            VALUES ('{f.AreaQuirofano}','{f.AreaQuirofano.ToString("N")[..20]}','Quirofano de prueba','QX');
            INSERT INTO almacen.articulo(clave,nombre,categoria_id,unidad_medida)
            SELECT '{clave}','Gasa de prueba',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad)
            SELECT '{existencia}',id,'{f.Zona}',5 FROM almacen.articulo WHERE clave='{clave}';
            """);

        const string solicitudes = "/api/solicitudes-insumos";
        var pedido = new { borradorId = Guid.NewGuid(), areaSolicitanteId = f.AreaQuirofano,
            moduloOrigen = "QX", prioridad = "NORMAL", partidas = new[] { new { clave, cantidad = 5 } } };
        await f.Estado(HttpStatusCode.OK, await qx.GetAsync("/api/articulos/" + clave));
        using var alta = await qx.PostAsJsonAsync(solicitudes, pedido);
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var original = await alta.Content.ReadFromJsonAsync<JsonElement>();
        using var repeticion = await qx.PostAsJsonAsync(solicitudes, pedido);
        Assert.Equal(HttpStatusCode.OK, repeticion.StatusCode);
        var repetida = await repeticion.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(original.GetProperty("id").GetGuid(), repetida.GetProperty("id").GetGuid());
        Assert.Equal(original.GetProperty("folio").GetString(), repetida.GetProperty("folio").GetString());

        await f.Estado(HttpStatusCode.Conflict, await qx.PostAsJsonAsync(solicitudes,
            pedido with { partidas = [new { clave, cantidad = 6 }] }));
        await f.Estado(HttpStatusCode.Forbidden, await qx.PostAsJsonAsync(solicitudes,
            pedido with { areaSolicitanteId = f.AreaPiso }));
        using var ajena = await piso.PostAsJsonAsync(solicitudes,
            pedido with { borradorId = Guid.NewGuid(), areaSolicitanteId = f.AreaPiso, moduloOrigen = "HOS" });
        Assert.Equal(HttpStatusCode.Created, ajena.StatusCode);
        var solicitudPiso = await ajena.Content.ReadFromJsonAsync<JsonElement>();
        await f.Estado(HttpStatusCode.NotFound, await qx.GetAsync(solicitudes + "/" +
            solicitudPiso.GetProperty("folio").GetString() + "/seguimiento"));

        var ruta = solicitudes + "/" + original.GetProperty("id").GetGuid();
        var seguimiento = solicitudes + "/" + original.GetProperty("folio").GetString();
        var decision = new { decision = "APROBAR", partidas = new[] { new { clave, cantidadAutorizada = 5 } } };
        var salida = new { operacionId = Guid.NewGuid(), lineas = new[] { new { existenciaId = existencia, cantidad = 5 } } };
        await f.Estado(HttpStatusCode.Forbidden, await qx.PatchAsJsonAsync(ruta + "/evaluacion", decision));
        await f.Estado(HttpStatusCode.Forbidden, await qx.PostAsJsonAsync(ruta + "/salidas", salida));
        await f.Estado(HttpStatusCode.OK, await supervisor.PatchAsJsonAsync(ruta + "/evaluacion", decision));
        await f.Estado(HttpStatusCode.OK, await almacenista.PostAsync(ruta + "/reservas", null));
        using var despacho = await almacenista.PostAsJsonAsync(ruta + "/salidas", salida);
        Assert.Equal(HttpStatusCode.OK, despacho.StatusCode);
        var comprobante = await despacho.Content.ReadFromJsonAsync<JsonElement>();
        await f.Estado(HttpStatusCode.OK, await qx.GetAsync(seguimiento + "/comprobantes/" + comprobante.GetProperty("folio").GetString()));
        var estado = await qx.GetFromJsonAsync<JsonElement>(seguimiento + "/seguimiento");
        Assert.Equal("SURTIDA", estado.GetProperty("estado").GetString());
        Assert.Equal(5m, estado.GetProperty("partidas")[0].GetProperty("despachada").GetDecimal());
    }
}
