using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TAIH_Almacen.Api.Controllers;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;
namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConExcepcionesEntregaAttribute : FactAttribute
{
    public ConExcepcionesEntregaAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_EXCEPCIONES")!="1")
            Skip="Requiere esquema hasta 016 y conexiones admin, escritor y replica.";
    }
}
public sealed class ExcepcionesEntregaHttpTests
{
    [ConExcepcionesEntrega]
    public async Task AclaracionConservaPedidoYPermiteConfirmar95UnaVezCon5Pendientes()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        var articulo=Guid.NewGuid();
        var ubicacion=Guid.NewGuid();
        var proveedor=Guid.NewGuid();
        var referencia="CU03-"+Guid.NewGuid().ToString("N");
        await using var preparar=db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
              SELECT @a,left(@a::text,20),'CU03 prueba',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@u,left(@u::text,20),'CENTRAL');
            INSERT INTO almacen.proveedor(id,razon_social) VALUES(@p,'Proveedor CU03');
            """);
        preparar.Parameters.AddWithValue("a",articulo);
        preparar.Parameters.AddWithValue("u",ubicacion);
        preparar.Parameters.AddWithValue("p",proveedor);
        await preparar.ExecuteNonQueryAsync();
        using var app=new WebApplicationFactory<Program>().WithWebHostBuilder(host=>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services=>services.AddAuthentication(options=>
            {
                options.DefaultAuthenticateScheme="PruebaExcepciones";
                options.DefaultChallengeScheme="PruebaExcepciones";
            }).AddScheme<AuthenticationSchemeOptions,OrigenRecepcionHttpTests.IdentidadPrueba>("PruebaExcepciones",_=>{}));
        });
        using var cliente=app.CreateClient();
        var pedido=new DatosEntregaPrevista(referencia,proveedor,DateTimeOffset.UtcNow,[new PartidaPrevista(articulo,100)]);
        using var alta=await cliente.PostAsJsonAsync("/api/entregas-previstas",pedido);
        Assert.Equal(HttpStatusCode.Created,alta.StatusCode);
        var entrega=(await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync("/api/entregas-previstas",pedido)).StatusCode);
        Guid excepcion=Guid.Empty;
        for(var n=0;n<2;n++)
        {
            using var respuesta=await cliente.PostAsJsonAsync("/api/entregas-previstas",pedido with { Partidas=[new PartidaPrevista(articulo,101)] });
            Assert.Equal(HttpStatusCode.Conflict,respuesta.StatusCode);
            var id=(await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("excepcionId").GetGuid();
            if(n==0) excepcion=id; else Assert.Equal(excepcion,id);
        }
        using var recepcion=await cliente.PostAsJsonAsync("/api/recepciones",new DatosRecepcion(
            referencia[..20],proveedor,"REMISION-CU03",referencia,entrega,
            [new DatosPartidaRecepcion(articulo,null,null,100,"CORRECTA",ubicacion,null,false)]));
        recepcion.EnsureSuccessStatusCode();
        var cuerpo=await recepcion.Content.ReadFromJsonAsync<JsonElement>();
        var recibo=cuerpo.GetProperty("id").GetGuid();
        var detalle=Assert.Single(cuerpo.GetProperty("partidas").EnumerateArray()).GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/validacion",
            new DatosValidacionRecepcion([new(detalle,95,5,0,"Cinco danadas","Separadas")]))).StatusCode);
        var operacion=new DatosConfirmacionRecepcion(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/confirmacion",operacion)).StatusCode);
        var seguimiento=await EsperarSeguimiento(cliente,referencia,"EN_EXCEPCION");
        Assert.Single(seguimiento.GetProperty("excepciones").EnumerateArray());
        var aclaracion=new AclaracionEntrega(referencia,"El pedido original es correcto","Pedido y remision cotejados");
        Assert.Equal(HttpStatusCode.BadRequest,(await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{excepcion}/aclaracion",
            aclaracion with { Evidencia="" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{excepcion}/aclaracion",
            aclaracion with { ReferenciaCorrecta="NO-REGISTRADA" })).StatusCode);
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{excepcion}/aclaracion",aclaracion)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{excepcion}/aclaracion",
            aclaracion with { Motivo="Cambiar el dictamen" })).StatusCode);
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/confirmacion",operacion)).StatusCode);
        // Otro identificador tampoco permite acreditar dos veces la misma recepcion.
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/confirmacion",
            new DatosConfirmacionRecepcion(Guid.NewGuid()))).StatusCode);
        seguimiento=await EsperarSeguimiento(cliente,referencia,"PARCIAL");
        Assert.Equal("ACLARADA",Assert.Single(seguimiento.GetProperty("excepciones").EnumerateArray()).GetProperty("estado").GetString());
        var consulta=await cliente.GetFromJsonAsync<EntregaPrevista>("/api/entregas-previstas/"+referencia);
        Assert.NotNull(consulta);
        var partida=Assert.Single(consulta.Partidas);
        Assert.Equal(100m,partida.CantidadPrevista);
        Assert.Equal(95m,partida.CantidadConfirmada);
        Assert.Equal(5m,partida.CantidadPendiente);
        // Una referencia aun inexistente conserva expediente sin inventar un pedido.
        var desconocida="SIN-"+Guid.NewGuid().ToString("N");
        var incidencia=new DatosExcepcionEntrega(Guid.NewGuid(),desconocida,"REFERENCIA_INEXISTENTE",
            "Remision sin pedido local",JsonSerializer.SerializeToElement(new { documento="REM-EXTERNA" }));
        for(var n=0;n<2;n++)
            Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync("/api/entregas-previstas/excepciones",incidencia)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/entregas-previstas/excepciones",incidencia with { Motivo="Otro dato" })).StatusCode);
        await EsperarSeguimiento(cliente,desconocida,"EN_EXCEPCION");
        Assert.Equal(HttpStatusCode.NotFound,(await cliente.GetAsync("/api/entregas-previstas/"+desconocida)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await cliente.PostAsJsonAsync($"/api/entregas-previstas/excepciones/{incidencia.Id}/aclaracion",
            aclaracion with { Motivo="La referencia correcta es el pedido registrado" })).StatusCode);
        // Origen desconocido: conflicto documentado, sin error de FK ni folio fantasma.
        var sinOrigen="ORIGEN-"+Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync("/api/entregas-previstas",
            pedido with { Referencia=sinOrigen,ProveedorId=Guid.NewGuid() })).StatusCode);
        await EsperarSeguimiento(cliente,sinOrigen,"EN_EXCEPCION");
        await using var comprobar=db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE articulo_id=@a AND ubicacion_id=@u),
              (SELECT sum(cantidad) FROM almacen.movimiento WHERE referencia_id=@r),
              (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r),
              (SELECT count(*) FROM almacen.entrega_prevista WHERE referencia=@ref),
              (SELECT count(*) FROM almacen.excepcion_entrega WHERE referencia=@ref),
              (SELECT proveedor_id FROM almacen.entrega_prevista WHERE referencia=@ref)
            """);
        comprobar.Parameters.AddWithValue("a",articulo);
        comprobar.Parameters.AddWithValue("u",ubicacion);
        comprobar.Parameters.AddWithValue("r",recibo);
        comprobar.Parameters.AddWithValue("ref",referencia);
        await using var filas=await comprobar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(95m,filas.GetDecimal(0));
        Assert.Equal(95m,filas.GetDecimal(1));
        Assert.Equal(1L,filas.GetInt64(2));
        Assert.Equal(1L,filas.GetInt64(3));
        Assert.Equal(1L,filas.GetInt64(4));
        Assert.Equal(proveedor,filas.GetGuid(5));
    }
    private static async Task<JsonElement> EsperarSeguimiento(HttpClient cliente,string referencia,string estado)
    {
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while(true)
        {
            using var respuesta=await cliente.GetAsync($"/api/entregas-previstas/{referencia}/seguimiento",plazo.Token);
            if(respuesta.StatusCode==HttpStatusCode.NotFound) { await Task.Delay(100,plazo.Token); continue; }
            respuesta.EnsureSuccessStatusCode();
            var datos=await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:plazo.Token);
            if(datos.GetProperty("estado").GetString()==estado) return datos;
            await Task.Delay(100,plazo.Token);
        }
    }
}
