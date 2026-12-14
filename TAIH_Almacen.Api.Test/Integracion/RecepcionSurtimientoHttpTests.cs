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
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConIntegracionSurtimientoAttribute : FactAttribute
{
    public ConIntegracionSurtimientoAttribute()
    {
        if(Environment.GetEnvironmentVariable("ALMACEN_TEST_INTEGRACION")!="1") Skip="Requiere base temporal v2 con migraciones hasta 017.";
    }
}
public sealed class RecepcionSurtimientoHttpTests
{
    [ConIntegracionSurtimiento]
    public async Task AmbosCaminosCompartenEntradaInclusoSimultaneosYPermitenSurtir()
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        using var app=new WebApplicationFactory<Program>().WithWebHostBuilder(host=>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services=>services.AddAuthentication(o=>
            {
                o.DefaultAuthenticateScheme="Integracion";o.DefaultChallengeScheme="Integracion";
            }).AddScheme<AuthenticationSchemeOptions,Identidad>("Integracion",_=>{}));
        });
        using var cliente=app.CreateClient();
        for(var escenario=0;escenario<4;escenario++)
        {
            var articulo=Guid.NewGuid();var lote=Guid.NewGuid();var origen=Guid.NewGuid();var destino=Guid.NewGuid();
            var saldo=Guid.NewGuid();var traslado=Guid.NewGuid();var folio=traslado.ToString("N")[..20];
            await using(var cmd=db.CreateCommand("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
                  SELECT @a,left(@a::text,20),'Integracion recepcion y surtimiento',id,'PZA',true,true
                  FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@l,@a,'LOTE-INTEGRADO',current_date+365);
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@o,left(@o::text,20),'CENTRAL'),(@d,left(@d::text,20),'CENTRAL');
                INSERT INTO almacen.transferencia(id,folio,origen,destino,estado,registrado_por)
                  VALUES(@t,left(@t::text,20),'ALMACEN-EMISOR','CENTRAL','DESPACHADA',@actor);
                INSERT INTO almacen.transferencia_detalle(transferencia_id,articulo_id,lote_id,cantidad_enviada)
                  VALUES(@t,@a,@l,20);
                """))
            {
                cmd.Parameters.AddWithValue("a",articulo);cmd.Parameters.AddWithValue("l",lote);
                cmd.Parameters.AddWithValue("o",origen);cmd.Parameters.AddWithValue("d",destino);
                cmd.Parameters.AddWithValue("t",traslado);cmd.Parameters.AddWithValue("actor",Identidad.Usuario);
                await cmd.ExecuteNonQueryAsync();
            }
            var preparada=await cliente.PostAsJsonAsync("/api/transferencias-internas",
                new DatosPreparacionTransferencia(Guid.NewGuid(),origen,destino,DateTimeOffset.UtcNow.AddHours(1),[new(saldo,20)]));
            Assert.Equal(HttpStatusCode.Conflict,preparada.StatusCode);
            var aceptadas=new PartidaRecibidaTransferencia[]{new(articulo,lote,18,"Dos faltantes documentadas")};
            var ruta25=$"/api/transferencias-internas/{traslado}/recepcion";
            Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta25,aceptadas)).StatusCode);
            await using var buscar=db.CreateCommand("SELECT id FROM almacen.transferencia_detalle WHERE transferencia_id=@t");
            buscar.Parameters.AddWithValue("t",traslado);
            var detalleTraslado=Assert.IsType<Guid>(await buscar.ExecuteScalarAsync());
            var captura=new DatosTraslado(folio,[new(detalleTraslado,18,destino,"CORRECTA",false)]);
            var revision = new RevisionOrigen(true, "ACTA-TRASLADO", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
                "Emisor", "Documento cotejado", "Sin restricciones pendientes", true);
            if (escenario == 3)
            {
                var completa = new DatosRecepcionCompletaTransferencia(folio, captura.Partidas, aceptadas, revision);
                var rutaCompleta = $"/api/transferencias-internas/{traslado}/recepcion-completa";
                (await cliente.PostAsJsonAsync(rutaCompleta, completa)).EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync(rutaCompleta, completa)).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(rutaCompleta,
                    completa with { FolioRecepcion = "FOLIO-DISTINTO" })).StatusCode);
            }
            using var importada=await cliente.PostAsJsonAsync($"/api/recepciones/transferencias/{traslado}",captura);
            importada.EnsureSuccessStatusCode();
            var recibo=(await importada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recepcionId").GetGuid();
            buscar.CommandText="SELECT id FROM almacen.recepcion_detalle WHERE recepcion_id=@t";
            buscar.Parameters["t"].Value=recibo;
            var detalle=Assert.IsType<Guid>(await buscar.ExecuteScalarAsync());
            if (escenario != 3)
            {
                (await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/validacion",
                    new DatosValidacionRecepcion([new(detalle,18,0,0,null,null)]))).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta25,aceptadas)).StatusCode);
                (await cliente.PostAsJsonAsync($"/api/recepciones/{recibo}/origen/revision",revision)).EnsureSuccessStatusCode();
            }
            var ruta04=$"/api/recepciones/{recibo}/confirmacion";
            var confirmar=new DatosConfirmacionRecepcion(traslado);
            if(escenario==0)
            {
                (await cliente.PostAsJsonAsync(ruta25,aceptadas)).EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync(ruta04,confirmar)).EnsureSuccessStatusCode();
            }
            else if(escenario==1)
            {
                (await cliente.PostAsJsonAsync(ruta04,confirmar with { OperacionId=Guid.NewGuid() })).EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync(ruta25,aceptadas)).EnsureSuccessStatusCode();
            }
            else
            {
                var resultados=await Task.WhenAll(cliente.PostAsJsonAsync(ruta25,aceptadas),cliente.PostAsJsonAsync(ruta04,confirmar));
                foreach(var respuesta in resultados) respuesta.EnsureSuccessStatusCode();
            }
            (await cliente.PostAsJsonAsync(ruta25,aceptadas)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta25,new[]{aceptadas[0] with { CantidadAceptada=19 }})).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync(ruta04,new DatosConfirmacionRecepcion(Guid.NewGuid()))).StatusCode);
            using var reimportada=await cliente.PostAsJsonAsync($"/api/recepciones/transferencias/{traslado}",captura);
            reimportada.EnsureSuccessStatusCode();
            Assert.Equal(recibo,(await reimportada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recepcionId").GetGuid());
            Guid saldoCentral;
            await using(var cmd=db.CreateCommand("""
                SELECT e.id,e.cantidad,t.origen,t.destino,t.estado,
                  (SELECT cantidad_recibida FROM almacen.transferencia_detalle WHERE transferencia_id=@t),
                  (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r),
                  (SELECT count(*) FROM almacen.outbox_evento WHERE agregado_id=@t AND tipo_evento='almacen.transferencia.diferencia_detectada')
                FROM almacen.existencia e CROSS JOIN almacen.transferencia t
                WHERE e.articulo_id=@a AND e.ubicacion_id=@d AND t.id=@t
                """))
            {
                cmd.Parameters.AddWithValue("t",traslado);cmd.Parameters.AddWithValue("r",recibo);
                cmd.Parameters.AddWithValue("e",saldo);cmd.Parameters.AddWithValue("a",articulo);cmd.Parameters.AddWithValue("d",destino);
                await using var filas=await cmd.ExecuteReaderAsync();Assert.True(await filas.ReadAsync());
                saldoCentral=filas.GetGuid(0);Assert.Equal(18m,filas.GetDecimal(1));Assert.Equal("ALMACEN-EMISOR",filas.GetString(2));
                Assert.Equal("CENTRAL",filas.GetString(3));Assert.Equal("RECIBIDA",filas.GetString(4));
                Assert.Equal(18m,filas.GetDecimal(5));Assert.Equal(1L,filas.GetInt64(6));Assert.Equal(1L,filas.GetInt64(7));

            }
            if(escenario==1)
            {
                var solicitud=Guid.NewGuid();
                await using(var cmd=db.CreateCommand("""
                    INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado,autorizado_por)
                      VALUES(@id,left(@id::text,20),@area,'URG',@autor,'AUTORIZADA',@aprobador);
                    INSERT INTO almacen.requisicion_detalle(requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada)
                      VALUES(@id,@a,8,8);
                    """))
                {
                    cmd.Parameters.AddWithValue("id",solicitud);cmd.Parameters.AddWithValue("area",Guid.NewGuid());
                    cmd.Parameters.AddWithValue("autor",Guid.NewGuid());cmd.Parameters.AddWithValue("aprobador",Identidad.Usuario);
                    cmd.Parameters.AddWithValue("a",articulo);await cmd.ExecuteNonQueryAsync();
                }
                for(var n=0;n<2;n++) (await cliente.PostAsync($"/api/solicitudes-insumos/{solicitud}/reservas",null)).EnsureSuccessStatusCode();
                var salida=new DatosConfirmacionSalida(Guid.NewGuid(),[new(saldoCentral,8)]);
                for(var n=0;n<2;n++) (await cliente.PostAsJsonAsync($"/api/solicitudes-insumos/{solicitud}/salidas",salida)).EnsureSuccessStatusCode();
                await using var cmdSaldo=db.CreateCommand("SELECT cantidad FROM almacen.existencia WHERE id=@id");
                cmdSaldo.Parameters.AddWithValue("id",saldoCentral);Assert.Equal(10m,await cmdSaldo.ExecuteScalarAsync());
            }
            if(escenario==0)
            {
                // El traslado anterior tiene dos faltantes: correctamente impide cerrar su retiro.
                (await cliente.PostAsJsonAsync($"/api/lotes/{lote}/retiro",new DatosRetiroLote("Alerta de lote"))).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/lotes/{lote}/retiro/cierre",
                    new DatosCierreRetiro("Hay una diferencia de traslado abierta"))).StatusCode);
                var retirado=Guid.NewGuid();var retenido=Guid.NewGuid();
                await using(var prepararRetiro=db.CreateCommand("""
                    INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@l,@a,'RETIRADO',current_date+365);
                    INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(@e,@a,@l,@u,5);
                    """))
                {
                    prepararRetiro.Parameters.AddWithValue("l",retirado);prepararRetiro.Parameters.AddWithValue("a",articulo);
                    prepararRetiro.Parameters.AddWithValue("e",retenido);prepararRetiro.Parameters.AddWithValue("u",destino);
                    await prepararRetiro.ExecuteNonQueryAsync();
                }
                (await cliente.PostAsJsonAsync($"/api/lotes/{retirado}/retiro",new DatosRetiroLote("Alerta confirmada"))).EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync($"/api/lotes/{retirado}/retiro/cierre",new DatosCierreRetiro("Sin destinos pendientes"))).EnsureSuccessStatusCode();
                // La retencion historica y su cierre administrativo no permiten una nueva entrada.
                await using var bloqueado=db.CreateCommand("UPDATE almacen.existencia SET cantidad=cantidad+1 WHERE id=@id");
                bloqueado.Parameters.AddWithValue("id",retenido);
                var error=await Assert.ThrowsAsync<PostgresException>(()=>bloqueado.ExecuteNonQueryAsync());
                Assert.Equal("P0001",error.SqlState);
                await using var noDespachar=db.CreateCommand("""
                    INSERT INTO almacen.movimiento(tipo,articulo_id,lote_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
                    VALUES('SALIDA',@a,@l,@u,1,17,'PRUEBA',@r,@actor)
                    """);
                noDespachar.Parameters.AddWithValue("a",articulo);noDespachar.Parameters.AddWithValue("l",retirado);
                noDespachar.Parameters.AddWithValue("u",destino);noDespachar.Parameters.AddWithValue("r",Guid.NewGuid());
                noDespachar.Parameters.AddWithValue("actor",Identidad.Usuario);
                Assert.Equal("P0001",(await Assert.ThrowsAsync<PostgresException>(()=>noDespachar.ExecuteNonQueryAsync())).SqlState);
                var nueva=Guid.NewGuid();
                using var entradaRetirada=await cliente.PostAsJsonAsync("/api/recepciones/origenes",new DatosRecepcionOrigen(nueva,
                    "DONACION","Donante",nueva.ToString(),nueva.ToString("N")[..20],null,null,
                    [new(articulo,"RETIRADO",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(365)),1,"CORRECTA",destino,null,false)]));
                entradaRetirada.EnsureSuccessStatusCode();
                buscar.Parameters["t"].Value=nueva;
                var partidaRetirada=Assert.IsType<Guid>(await buscar.ExecuteScalarAsync());
                (await cliente.PostAsJsonAsync($"/api/recepciones/{nueva}/validacion",new DatosValidacionRecepcion([new(partidaRetirada,1,0,0,null,null)]))).EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync($"/api/recepciones/{nueva}/origen/revision",new RevisionOrigen(true,"DOCUMENTO",
                    DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),"Donante","Documento revisado","Sin restricciones",true))).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.Conflict,(await cliente.PostAsJsonAsync($"/api/recepciones/{nueva}/confirmacion",new DatosConfirmacionRecepcion(Guid.NewGuid()))).StatusCode);
                await using var verificarRetiro=db.CreateCommand("SELECT cantidad FROM almacen.existencia WHERE id=@e");
                verificarRetiro.Parameters.AddWithValue("e",retenido);
                Assert.Equal(5m,await verificarRetiro.ExecuteScalarAsync());
            }
        }
    }
    [ConIntegracionSurtimiento]
    public async Task SustitucionRequiereDictamenYDespachaUnaVezConComprobanteOriginal()
    {
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services => services.AddAuthentication(o =>
            {
                o.DefaultAuthenticateScheme = "Integracion";
                o.DefaultChallengeScheme = "Integracion";
            }).AddScheme<AuthenticationSchemeOptions, Identidad>("Integracion", _ => {}));
        });
        using var cliente = app.CreateClient();
        var ids = Enumerable.Range(0, 9).Select(_ => Guid.NewGuid()).ToArray();
        var (original, sustituto, ubicacion, existencia, presentacion, equivalencia, solicitud, partida, operacion) =
            (ids[0], ids[1], ids[2], ids[3], ids[4], ids[5], ids[6], ids[7], ids[8]);
        var folio = $"CU18-{solicitud:N}"[..20];
        var claveOriginal = folio + "-ORI";
        var claveSustituto = folio + "-SUS";
        await using (var datos = db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
            SELECT x.id,x.clave,x.clave,c.id,'PZA'
            FROM (VALUES (@original,@claveOriginal),(@sustituto,@claveSustituto)) x(id,clave)
            CROSS JOIN (SELECT id FROM almacen.categoria LIMIT 1) c;
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES (@ubicacion,@folio,'CENTRAL');
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad)
            VALUES (@existencia,@sustituto,@ubicacion,10);
            INSERT INTO almacen.presentacion_articulo(id,articulo_id,clave,unidades_base)
            VALUES (@presentacion,@sustituto,'CAJA-3',3);
            INSERT INTO almacen.equivalencia_insumo(id,articulo_original_id,presentacion_sustituta_id,
                unidades_originales_por_presentacion,requiere_dictamen,aprobado_por)
            VALUES (@equivalencia,@original,@presentacion,2,true,@operador);
            INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado)
            VALUES (@solicitud,@folio,gen_random_uuid(),'QX',@operador,'AUTORIZADA');
            INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada)
            VALUES (@partida,@solicitud,@original,5,5);
            """))
        {
            datos.Parameters.AddWithValue("original", original);
            datos.Parameters.AddWithValue("sustituto", sustituto);
            datos.Parameters.AddWithValue("claveOriginal", claveOriginal);
            datos.Parameters.AddWithValue("claveSustituto", claveSustituto);
            datos.Parameters.AddWithValue("folio", folio);
            datos.Parameters.AddWithValue("ubicacion", ubicacion);
            datos.Parameters.AddWithValue("existencia", existencia);
            datos.Parameters.AddWithValue("presentacion", presentacion);
            datos.Parameters.AddWithValue("equivalencia", equivalencia);
            datos.Parameters.AddWithValue("solicitud", solicitud);
            datos.Parameters.AddWithValue("partida", partida);
            datos.Parameters.AddWithValue("operador", Identidad.Usuario);
            await datos.ExecuteNonQueryAsync();
        }

        const string ruta = "/api/sustituciones";
        var propuesta = new DatosPropuestaSustitucion(partida, equivalencia, 2);
        var despacho = new DatosDespachoSustitucion(operacion, existencia);
        async Task<string> Proponer()
        {
            using var respuesta = await cliente.PostAsJsonAsync(ruta, propuesta);
            Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
            return ruta + "/" + (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        var rechazada = await Proponer();
        using (var respuesta = await cliente.PostAsJsonAsync(rechazada + "/conformidad",
            new DatosDecisionSustitucion(false, "Registro de la respuesta", "Rechazo del área")))
            Assert.Equal("RECHAZADA", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        using (var respuesta = await cliente.PostAsJsonAsync(rechazada + "/despacho", despacho))
            Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);

        var vigente = await Proponer();
        using (var respuesta = await cliente.PostAsJsonAsync(vigente + "/conformidad",
            new DatosDecisionSustitucion(true, "Conformidad documentada", null)))
            Assert.Equal("PENDIENTE_DE_VALIDACION", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        using (var respuesta = await cliente.PostAsJsonAsync(vigente + "/despacho", despacho))
            Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        using (var respuesta = await cliente.PostAsJsonAsync(vigente + "/dictamen",
            new DatosDecisionSustitucion(true, "Dictamen aprobado", null)))
            Assert.Equal("AUTORIZADA", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());

        using var salida = await cliente.PostAsJsonAsync(vigente + "/despacho", despacho);
        salida.EnsureSuccessStatusCode();
        var salidaJson = await salida.Content.ReadFromJsonAsync<JsonElement>();
        var folioSalida = salidaJson.GetProperty("folioSalida").GetString();
        Assert.Equal(claveOriginal, salidaJson.GetProperty("claveOriginal").GetString());
        Assert.Equal(claveSustituto, salidaJson.GetProperty("claveSustituta").GetString());
        Assert.Equal(4m, salidaJson.GetProperty("cantidadOriginalEquivalente").GetDecimal());
        Assert.Equal(6m, salidaJson.GetProperty("cantidadSustituta").GetDecimal());
        using (var repetida = await cliente.PostAsJsonAsync(vigente + "/despacho", despacho))
            Assert.Equal(folioSalida, (await repetida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folioSalida").GetString());
        using (var distinta = await cliente.PostAsJsonAsync(vigente + "/despacho", despacho with { OperacionId = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.Conflict, distinta.StatusCode);

        var rutaComprobante = $"/api/solicitudes-insumos/{folio}/comprobantes/{folioSalida}";
        for (var intento = 0; intento < 20; intento++)
        {
            using var respuesta = await cliente.GetAsync(rutaComprobante);
            if (respuesta.StatusCode == HttpStatusCode.NotFound && intento < 19)
            {
                await Task.Delay(150);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            var comprobante = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(claveSustituto,
                comprobante.GetProperty("sustitucion").GetProperty("claveSustituta").GetString());
            break;
        }

        await using var verificar = db.CreateCommand("""
            SELECT e.cantidad,d.cantidad_surtida,d.cantidad_autorizada,s.estado,
                (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@operacion)
            FROM almacen.existencia e
            JOIN almacen.requisicion_detalle d ON d.id=@partida
            JOIN almacen.requisicion_interna s ON s.id=d.requisicion_id
            WHERE e.id=@existencia
            """);
        verificar.Parameters.AddWithValue("operacion", operacion);
        verificar.Parameters.AddWithValue("existencia", existencia);
        verificar.Parameters.AddWithValue("partida", partida);
        await using var resultado = await verificar.ExecuteReaderAsync();
        Assert.True(await resultado.ReadAsync());
        Assert.Equal(4m, resultado.GetDecimal(0));
        Assert.Equal(4m, resultado.GetDecimal(1));
        Assert.Equal(5m, resultado.GetDecimal(2));
        Assert.Equal("SURTIDA_PARCIAL", resultado.GetString(3));
        Assert.Equal(1L, resultado.GetInt64(4));
    }

    [ConIntegracionSurtimiento]
    public async Task ReservasCompitenPorSaldoYFarmaciaRecibeComprobantePorEmpaque()
    {
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services => services.AddAuthentication(o =>
            {
                o.DefaultAuthenticateScheme = "Integracion";
                o.DefaultChallengeScheme = "Integracion";
            }).AddScheme<AuthenticationSchemeOptions, Identidad>("Integracion", _ => {}));
        });
        using var cliente = app.CreateClient();
        var articulo = Guid.NewGuid();
        var ubicacion = Guid.NewGuid();
        var existencia = Guid.NewGuid();
        var presentacion = Guid.NewGuid();
        var primerBorrador = Guid.NewGuid();
        var segundoBorrador = Guid.NewGuid();
        var area = Guid.Parse("00000000-0000-4000-8000-000000005109");
        var lote = Guid.NewGuid();
        var equipo = Guid.NewGuid();
        var caducidad = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(365));
        var clave = $"CU38-{articulo:N}"[..20];
        await using (var preparar = db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
            SELECT @articulo,@clave,@clave,id,'PZA',true,true FROM almacen.categoria LIMIT 1;
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,tipo)
            SELECT @equipo,@clave || '-EQ','Equipo de prueba',id,'PZA','EQUIPO' FROM almacen.categoria LIMIT 1;
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES (@ubicacion,@clave,'CENTRAL');
            INSERT INTO almacen.lote(id,articulo_id,lote,caducidad)
            VALUES (@lote,@articulo,'LOTE-CU38',@caducidad);
            INSERT INTO almacen.equipo_hospitalario(articulo_id,numero_inventario,ubicacion_id)
            VALUES (@equipo,'INV-ALM-TEST-' || @clave,@ubicacion);
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,lote_id,cantidad)
            VALUES (@existencia,@articulo,@ubicacion,@lote,350);
            INSERT INTO almacen.presentacion_articulo(id,articulo_id,clave,unidades_base)
            VALUES (@presentacion,@articulo,'CAJA-100',100);
            """))
        {
            preparar.Parameters.AddWithValue("articulo", articulo);
            preparar.Parameters.AddWithValue("ubicacion", ubicacion);
            preparar.Parameters.AddWithValue("existencia", existencia);
            preparar.Parameters.AddWithValue("presentacion", presentacion);
            preparar.Parameters.AddWithValue("equipo", equipo);
            preparar.Parameters.AddWithValue("lote", lote);
            preparar.Parameters.AddWithValue("caducidad", caducidad);
            preparar.Parameters.AddWithValue("clave", clave);
            await preparar.ExecuteNonQueryAsync();
        }

        for (var intento = 0; intento < 20; intento++)
        {
            using var respuesta = await cliente.GetAsync($"/api/articulos/{clave}-EQ");
            if (respuesta.StatusCode == HttpStatusCode.NotFound && intento < 19)
            {
                await Task.Delay(150);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            var datos = (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal("articulo", datos.GetProperty("type").GetString());
            Assert.Equal("EQUIPO", datos.GetProperty("attributes").GetProperty("tipo").GetString());
            Assert.Equal(1m, datos.GetProperty("attributes").GetProperty("existencia").GetDecimal());
            break;
        }

        const string solicitudes = "/api/solicitudes-insumos";
        DatosSolicitudInsumos Pedido(Guid borrador, PartidaSolicitud partida)
            => new(borrador, area, "FARMACIA", "NORMAL", [partida]);

        async Task<ResultadoSolicitudInsumos> Registrar(DatosSolicitudInsumos datos)
        {
            using var respuesta = await cliente.PostAsJsonAsync(solicitudes, datos);
            Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
            return (await respuesta.Content.ReadFromJsonAsync<ResultadoSolicitudInsumos>())!;
        }

        var pedido = Pedido(primerBorrador, new(clave, 3, "CAJA-100"));
        var pedidoPrimero = await Registrar(pedido);
        var pedidoSegundo = await Registrar(Pedido(segundoBorrador, new(clave, 3, "CAJA-100")));
        var pedidoEnPiezas = await Registrar(Pedido(Guid.NewGuid(), new(clave, 5)));
        var primera = pedidoPrimero.Id!.Value;
        var segunda = pedidoSegundo.Id!.Value;

        using (var inexistente = await cliente.PostAsJsonAsync(solicitudes,
            Pedido(Guid.NewGuid(), new(clave, 1, "NO-EXISTE"))))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, inexistente.StatusCode);
        using (var fraccion = await cliente.PostAsJsonAsync(solicitudes,
            Pedido(Guid.NewGuid(), new(clave, 1.5m, "CAJA-100"))))
            Assert.Equal(HttpStatusCode.BadRequest, fraccion.StatusCode);
        using (var otroPedido = await cliente.PostAsJsonAsync(solicitudes, Pedido(primerBorrador, new(clave, 300))))
            Assert.Equal(HttpStatusCode.Conflict, otroPedido.StatusCode);

        await using (var prepararDespacho = db.CreateCommand("""
            UPDATE almacen.requisicion_interna SET estado='AUTORIZADA' WHERE id IN (@primera,@segunda);
            UPDATE almacen.requisicion_detalle SET cantidad_autorizada=cantidad_solicitada
            WHERE requisicion_id IN (@primera,@segunda);
            UPDATE almacen.presentacion_articulo SET unidades_base=120 WHERE id=@presentacion;
            """))
        {
            prepararDespacho.Parameters.AddWithValue("primera", primera);
            prepararDespacho.Parameters.AddWithValue("segunda", segunda);
            prepararDespacho.Parameters.AddWithValue("presentacion", presentacion);
            await prepararDespacho.ExecuteNonQueryAsync();
        }

        using (var repetido = await cliente.PostAsJsonAsync(solicitudes, pedido))
        {
            Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
            Assert.Equal(primera, (await repetido.Content.ReadFromJsonAsync<ResultadoSolicitudInsumos>())!.Id);
        }

        await using (var cantidadBase = db.CreateCommand("""
            SELECT cantidad_solicitada FROM almacen.requisicion_detalle WHERE requisicion_id=@pedido
            """))
        {
            cantidadBase.Parameters.AddWithValue("pedido", pedidoEnPiezas.Id!.Value);
            Assert.Equal(5m, await cantidadBase.ExecuteScalarAsync());
        }

        async Task<decimal> Reservar(Guid solicitud)
        {
            using var respuesta = await cliente.PostAsync($"/api/solicitudes-insumos/{solicitud}/reservas", null);
            respuesta.EnsureSuccessStatusCode();
            var resultado = await respuesta.Content.ReadFromJsonAsync<ResultadoReserva>();
            return Assert.Single(resultado!.Partidas).Reservada;
        }

        var reservas = await Task.WhenAll(Reservar(primera), Reservar(segunda));
        Assert.Equal(new[] { 50m, 300m }, reservas.Order().ToArray());
        var ganadora = reservas[0] == 300m ? primera : segunda;
        Assert.Equal(300m, await Reservar(ganadora));

        var despacho = new DatosConfirmacionSalida(Guid.NewGuid(), [new(existencia, 2, presentacion)]);
        var url = $"/api/solicitudes-insumos/{ganadora}/salidas";
        using var registrada = await cliente.PostAsJsonAsync(url, despacho);
        registrada.EnsureSuccessStatusCode();
        var salida = await registrada.Content.ReadFromJsonAsync<ComprobanteDespacho>();
        Assert.NotNull(salida);
        Assert.Equal(200m, salida.Despachado);
        Assert.Equal(100m, salida.Pendiente);
        Assert.Equal(2m, Assert.Single(salida.Empaques!).Empaques);
        using var repetida = await cliente.PostAsJsonAsync(url, despacho);
        repetida.EnsureSuccessStatusCode();
        Assert.Equal(salida.Folio, (await repetida.Content.ReadFromJsonAsync<ComprobanteDespacho>())!.Folio);

        var rutaComprobante = $"/api/solicitudes-insumos/{(ganadora == primera ? pedidoPrimero.Folio : pedidoSegundo.Folio)}/comprobantes/{salida.Folio}";
        JsonElement comprobante = default;
        for (var intento = 0; intento < 20; intento++)
        {
            using var respuesta = await cliente.GetAsync(rutaComprobante);
            if (respuesta.StatusCode == HttpStatusCode.NotFound && intento < 19)
            {
                await Task.Delay(150);
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            comprobante = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("attachment", respuesta.Content.Headers.ContentDisposition?.DispositionType);
            break;
        }
        Assert.Equal(200m, comprobante.GetProperty("empaques")[0].GetProperty("UnidadesBase").GetDecimal());
        var partidaComprobante = comprobante.GetProperty("partidas")[0];
        Assert.Equal("LOTE-CU38", partidaComprobante.GetProperty("numeroLote").GetString());
        Assert.Equal(caducidad.ToString("yyyy-MM-dd"), partidaComprobante.GetProperty("fechaCaducidad").GetString());
        Assert.Equal(200m, partidaComprobante.GetProperty("cantidadSurtida").GetDecimal());
        var detalle = partidaComprobante.GetProperty("partidaSalidaId").GetGuid();
        var acuse = new DatosAcuseSalida([new(detalle, 199, 1, "Empaque danado")]);
        async Task<HttpResponseMessage> Acusar(Guid ambito, bool servicio = true)
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Post, $"/api/salidas/{salida.Folio}/acuse");
            peticion.Headers.Add("X-Area-Prueba", ambito.ToString());
            if (servicio)
                peticion.Headers.Add("X-Servicio-Acuse-Prueba", "urg-backend");
            peticion.Content = JsonContent.Create(acuse);
            return await cliente.SendAsync(peticion);
        }

        using (var ajena = await Acusar(Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.NotFound, ajena.StatusCode);
        using var acuseInicial = await Acusar(area);
        acuseInicial.EnsureSuccessStatusCode();
        var confirmacion = await acuseInicial.Content.ReadFromJsonAsync<ResultadoAcuse>();
        Assert.Equal(199m, confirmacion!.Aceptada);
        Assert.Equal(1m, confirmacion.Rechazada);
        using var acuseRepetido = await Acusar(area, servicio: false);
        acuseRepetido.EnsureSuccessStatusCode();
        Assert.Equal(confirmacion, await acuseRepetido.Content.ReadFromJsonAsync<ResultadoAcuse>());

        var folioPedido = ganadora == primera ? pedidoPrimero.Folio : pedidoSegundo.Folio;
        for (var intento = 0; intento < 20; intento++)
        {
            using var respuesta = await cliente.GetAsync($"/api/solicitudes-insumos/{folioPedido}/seguimiento");
            respuesta.EnsureSuccessStatusCode();
            var seguimiento = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
            var partidaSeguimiento = Assert.Single(seguimiento.GetProperty("partidas").EnumerateArray());
            if (partidaSeguimiento.GetProperty("entregada").GetDecimal() == 0 && intento < 19)
            {
                await Task.Delay(150);
                continue;
            }
            Assert.Equal("SURTIDA_PARCIAL", seguimiento.GetProperty("estado").GetString());
            Assert.Equal(300m, partidaSeguimiento.GetProperty("aprobada").GetDecimal());
            Assert.Equal(200m, partidaSeguimiento.GetProperty("despachada").GetDecimal());
            Assert.Equal(199m, partidaSeguimiento.GetProperty("entregada").GetDecimal());
            Assert.Equal(100m, partidaSeguimiento.GetProperty("pendiente").GetDecimal());
            Assert.Equal(salida.Folio, Assert.Single(seguimiento.GetProperty("comprobantes").EnumerateArray())
                .GetProperty("folio").GetString());
            break;
        }

        await using var verificar = db.CreateCommand("""
            SELECT e.cantidad,e.reservada,
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@operacion),
                   (SELECT count(*) FROM almacen.bitacora WHERE entidad_id=@operacion AND accion='ACUSE_SALIDA')
            FROM almacen.v_existencia_disponible e WHERE e.id=@existencia
            """);
        verificar.Parameters.AddWithValue("operacion", despacho.OperacionId);
        verificar.Parameters.AddWithValue("existencia", existencia);
        await using var filas = await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(150m, filas.GetDecimal(0));
        Assert.Equal(150m, filas.GetDecimal(1));
        Assert.Equal(1L, filas.GetInt64(2));
        Assert.Equal(1L, filas.GetInt64(3));
        await filas.DisposeAsync();

        using var faltantes = await cliente.GetAsync($"/api/solicitudes-insumos/{ganadora}/faltantes");
        faltantes.EnsureSuccessStatusCode();
        var datosFaltante = await faltantes.Content.ReadFromJsonAsync<JsonElement>();
        var partida = datosFaltante.GetProperty("partidas")[0].GetProperty("partidaId").GetGuid();
        var rutaCierre = $"/api/solicitudes-insumos/{ganadora}/partidas/{partida}/cierre-faltante";
        using (var sinMotivo = await cliente.PostAsJsonAsync(rutaCierre, new DatosCierreFaltante(" ")))
            Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);

        var motivo = new DatosCierreFaltante("El area ya no requiere el resto");
        using var cierre = await cliente.PostAsJsonAsync(rutaCierre, motivo);
        cierre.EnsureSuccessStatusCode();
        var detalleCierre = await cierre.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(300m, detalleCierre.GetProperty("autorizada").GetDecimal());
        Assert.Equal(200m, detalleCierre.GetProperty("despachada").GetDecimal());
        Assert.Equal(100m, detalleCierre.GetProperty("cerrada").GetDecimal());
        Assert.Equal(0m, detalleCierre.GetProperty("pendiente").GetDecimal());

        using var otroCierre = await cliente.PostAsJsonAsync(rutaCierre, motivo);
        otroCierre.EnsureSuccessStatusCode();
        Assert.Equal(detalleCierre.GetProperty("cerradaEn").GetString(),
            (await otroCierre.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cerradaEn").GetString());
        using (var distinto = await cliente.PostAsJsonAsync(rutaCierre, new DatosCierreFaltante("Motivo distinto")))
            Assert.Equal(HttpStatusCode.Conflict, distinto.StatusCode);
        using (var posterior = await cliente.PostAsJsonAsync(url,
            new DatosConfirmacionSalida(Guid.NewGuid(), [new(existencia, 1, presentacion)])))
            Assert.Equal(HttpStatusCode.Conflict, posterior.StatusCode);

        await using var saldoCierre = db.CreateCommand("""
            SELECT e.cantidad,e.reservada,
                (SELECT count(*) FROM almacen.bitacora WHERE entidad_id=@solicitud AND accion='FALTANTE_CERRADO'),
                (SELECT count(*) FROM almacen.salida WHERE requisicion_id=@solicitud)
            FROM almacen.v_existencia_disponible e WHERE e.id=@existencia
            """);
        saldoCierre.Parameters.AddWithValue("solicitud", ganadora);
        saldoCierre.Parameters.AddWithValue("existencia", existencia);
        await using var verCierre = await saldoCierre.ExecuteReaderAsync();
        Assert.True(await verCierre.ReadAsync());
        Assert.Equal(150m, verCierre.GetDecimal(0));
        Assert.Equal(50m, verCierre.GetDecimal(1));
        Assert.Equal(1L, verCierre.GetInt64(2));
        Assert.Equal(1L, verCierre.GetInt64(3));
        await verCierre.DisposeAsync();

        const string rutaDevolucion = "/api/devoluciones-internas";
        var devolucion = new DatosDevolucionInterna(Guid.NewGuid(), detalle, 1, "SELLADO", "Sobrante", "REINTEGRO");
        using var primeraDevolucion = await cliente.PostAsJsonAsync(rutaDevolucion, devolucion);
        primeraDevolucion.EnsureSuccessStatusCode();
        var registradaDevolucion = await primeraDevolucion.Content.ReadFromJsonAsync<DevolucionInternaResultado>();
        Assert.Equal(199m, registradaDevolucion!.PendienteDeDevolver);

        using var otraDevolucion = await cliente.PostAsJsonAsync(rutaDevolucion, devolucion with { OperacionId = Guid.NewGuid() });
        otraDevolucion.EnsureSuccessStatusCode();
        using var reintentoDevolucion = await cliente.PostAsJsonAsync(rutaDevolucion, devolucion);
        reintentoDevolucion.EnsureSuccessStatusCode();
        Assert.Equal(registradaDevolucion, await reintentoDevolucion.Content.ReadFromJsonAsync<DevolucionInternaResultado>());

        using var datosDistintos = await cliente.PostAsJsonAsync(rutaDevolucion, devolucion with { Cantidad = 2 });
        Assert.Equal(HttpStatusCode.Conflict, datosDistintos.StatusCode);
        await using var saldoDevuelto = db.CreateCommand("""
            SELECT e.cantidad, (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@operacion)
            FROM almacen.existencia e WHERE e.id=@existencia
            """);
        saldoDevuelto.Parameters.AddWithValue("operacion", devolucion.OperacionId);
        saldoDevuelto.Parameters.AddWithValue("existencia", existencia);
        await using var devoluciones = await saldoDevuelto.ExecuteReaderAsync();
        Assert.True(await devoluciones.ReadAsync());
        Assert.Equal(152m, devoluciones.GetDecimal(0));
        Assert.Equal(1L, devoluciones.GetInt64(1));

    }

    [ConIntegracionSurtimiento]
    public async Task MermaRetenidaExigeOtroAutorizadorYUnaSolaBajaAntesDeDisponer()
    {
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services => services.AddAuthentication(o =>
            {
                o.DefaultAuthenticateScheme = "Integracion";
                o.DefaultChallengeScheme = "Integracion";
            }).AddScheme<AuthenticationSchemeOptions, Identidad>("Integracion", _ => {}));
        });
        using var cliente = app.CreateClient();
        var articulo = Guid.NewGuid();
        var ubicacion = Guid.NewGuid();
        var existencia = Guid.NewGuid();
        var id = Guid.NewGuid();
        var autorizador = Guid.NewGuid();
        var clave = $"CU31-{articulo:N}"[..20];
        await using (var preparar = db.CreateCommand("""
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
            SELECT @articulo,@clave,@clave,id,'PZA' FROM almacen.categoria LIMIT 1;
            INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES (@ubicacion,@clave,'CENTRAL');
            INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad)
            VALUES (@existencia,@articulo,@ubicacion,10);
            """))
        {
            preparar.Parameters.AddWithValue("articulo", articulo);
            preparar.Parameters.AddWithValue("ubicacion", ubicacion);
            preparar.Parameters.AddWithValue("existencia", existencia);
            preparar.Parameters.AddWithValue("clave", clave);
            await preparar.ExecuteNonQueryAsync();
        }

        const string url = "/api/mermas";
        var autorizacion = new DatosBajaMerma("DICTAMEN-01");
        var disposicion = new DatosDisposicionMerma("DESTRUCCION", "ACTA-01");
        async Task<HttpResponseMessage> EnviarComo<T>(string ruta, T datos, Guid usuario)
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Post, ruta);
            peticion.Headers.Add("X-Usuario-Prueba", usuario.ToString());
            peticion.Content = JsonContent.Create(datos);
            return await cliente.SendAsync(peticion);
        }

        var reporte = new DatosReporteMerma(id, existencia, null, 2, "DANO", "Empaque danado");
        using var registrada = await cliente.PostAsJsonAsync(url, reporte);
        registrada.EnsureSuccessStatusCode();
        Assert.Equal(2m, (await registrada.Content.ReadFromJsonAsync<MermaReportada>())!.CantidadRetenida);
        using (var anticipada = await EnviarComo($"{url}/{id}/disposicion", disposicion, autorizador))
            Assert.Equal(HttpStatusCode.Conflict, anticipada.StatusCode);
        using (var propia = await cliente.PostAsJsonAsync($"{url}/{id}/autorizacion", autorizacion))
            Assert.Equal(HttpStatusCode.Conflict, propia.StatusCode);

        for (var intento = 0; intento < 2; intento++)
        {
            using var baja = await EnviarComo($"{url}/{id}/autorizacion", autorizacion, autorizador);
            baja.EnsureSuccessStatusCode();
            Assert.Equal("BAJA_AUTORIZADA", (await baja.Content.ReadFromJsonAsync<EstadoMerma>())!.Estado);
        }

        using var finalizada = await EnviarComo($"{url}/{id}/disposicion", disposicion, autorizador);
        finalizada.EnsureSuccessStatusCode();
        Assert.Equal("DISPUESTA", (await finalizada.Content.ReadFromJsonAsync<EstadoMerma>())!.Estado);

        await using var verificar = db.CreateCommand("""
            SELECT e.cantidad,e.cuarentena,
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@id AND tipo='MERMA'),
                   (SELECT count(*) FROM almacen.bitacora WHERE entidad_id=@id
                     AND accion IN ('MERMA_BAJA_AUTORIZADA','MERMA_DISPOSICION_REGISTRADA'))
            FROM almacen.v_existencia_disponible e WHERE e.id=@existencia
            """);
        verificar.Parameters.AddWithValue("id", id);
        verificar.Parameters.AddWithValue("existencia", existencia);
        await using var filas = await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal(8m, filas.GetDecimal(0));
        Assert.Equal(0m, filas.GetDecimal(1));
        Assert.Equal(1L, filas.GetInt64(2));
        Assert.Equal(2L, filas.GetInt64(3));
    }

    [ConIntegracionSurtimiento]
    public async Task AutorizacionParcialPersisteCantidadYMotivoSinPermitirAutoautorizacion()
    {
        await using var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR")
            }));
            host.ConfigureServices(services => services.AddAuthentication(o =>
            {
                o.DefaultAuthenticateScheme = "Integracion";
                o.DefaultChallengeScheme = "Integracion";
            }).AddScheme<AuthenticationSchemeOptions, Identidad>("Integracion", _ => {}));
        });
        using var cliente = app.CreateClient();
        var area = Guid.NewGuid();
        var autorizador = Guid.NewGuid();
        var clave = $"CU15-{area:N}"[..20];
        await using (var preparar = db.CreateCommand("""
            INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo)
            VALUES (@area,@clave,'Area de prueba CU-15','BS');
            INSERT INTO almacen.articulo(clave,nombre,categoria_id,unidad_medida)
            SELECT @clave,@clave,id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
            """))
        {
            preparar.Parameters.AddWithValue("area", area);
            preparar.Parameters.AddWithValue("clave", clave);
            await preparar.ExecuteNonQueryAsync();
        }

        using var creada = await cliente.PostAsJsonAsync("/api/solicitudes-insumos",
            new DatosSolicitudInsumos(Guid.NewGuid(), area, "BS", "NORMAL", [new(clave, 10)]));
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var registrada = await creada.Content.ReadFromJsonAsync<ResultadoSolicitudInsumos>();
        var solicitud = registrada!.Id!.Value;
        var ruta = $"/api/solicitudes-insumos/{solicitud}/evaluacion";
        const string motivo = "Solo se requieren ocho piezas en este turno";

        async Task<HttpResponseMessage> Evaluar(Guid usuario, string? justificacion)
        {
            using var peticion = new HttpRequestMessage(HttpMethod.Patch, ruta);
            peticion.Headers.Add("X-Usuario-Prueba", usuario.ToString());
            peticion.Content = JsonContent.Create(new DatosEvaluacionSolicitud("APROBAR", null,
                [new(clave, 8, justificacion)]));
            return await cliente.SendAsync(peticion);
        }

        using (var propia = await Evaluar(Identidad.Usuario, motivo))
            Assert.Equal(HttpStatusCode.Conflict, propia.StatusCode);
        using (var sinMotivo = await Evaluar(autorizador, null))
            Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);
        using (var aprobada = await Evaluar(autorizador, motivo))
        {
            aprobada.EnsureSuccessStatusCode();
            var resultado = await aprobada.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(registrada.Folio, resultado.GetProperty("folio").GetString());
            Assert.Equal("APROBAR", resultado.GetProperty("decision").GetString());
        }

        await using var verificar = db.CreateCommand("""
            SELECT s.estado, s.autorizado_por, d.cantidad_solicitada, d.cantidad_autorizada,
                   b.detalle->'partidas'->0->>'motivo', b.usuario_id
            FROM almacen.requisicion_interna s
            JOIN almacen.requisicion_detalle d ON d.requisicion_id=s.id
            JOIN almacen.bitacora b ON b.entidad_id=s.id AND b.accion='SOLICITUD_AUTORIZADA'
            WHERE s.id=@id
            """);
        verificar.Parameters.AddWithValue("id", solicitud);
        await using var filas = await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync());
        Assert.Equal("AUTORIZADA", filas.GetString(0));
        Assert.Equal(autorizador, filas.GetGuid(1));
        Assert.Equal(10m, filas.GetDecimal(2));
        Assert.Equal(8m, filas.GetDecimal(3));
        Assert.Equal(motivo, filas.GetString(4));
        Assert.Equal(autorizador, filas.GetGuid(5));
        Assert.False(await filas.ReadAsync());
    }

    public sealed class Identidad(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var permisos=new[]{"almacen.recepcion.gestionar","almacen.recepcion.origenes.autorizar",
                "almacen.transferencias.autorizar","almacen.transferencias.despachar","almacen.transferencias.recibir",
                "almacen.solicitudes.reservar","almacen.solicitudes.despachar","almacen.lotes.retirar",
                "almacen.sustituciones.gestionar","almacen.sustituciones.dictaminar","almacen.solicitudes.seguimiento.global","almacen.solicitudes.recibir",
                "almacen.solicitudes.crear","almacen.solicitudes.autorizar","almacen.solicitudes.cerrar-faltante","almacen.mermas.reportar","almacen.mermas.autorizar","almacen.mermas.disponer","almacen.catalogo.leer","almacen.solicitudes.devolver"};
            var usuario = Guid.TryParse(Request.Headers["X-Usuario-Prueba"].ToString(), out var actor)
                ? actor : Usuario;
            var claims = permisos.Select(p => new Claim("permiso", p));
            claims = Request.Headers["X-Servicio-Acuse-Prueba"].ToString() == "urg-backend"
                ? claims.Concat([new("rol", "SERVICIO"), new("sub", "urg-backend"),
                    new("almacen_solicitante", usuario.ToString())])
                : claims.Append(new Claim(ClaimTypes.NameIdentifier, usuario.ToString()));
            if (Guid.TryParse(Request.Headers["X-Area-Prueba"].ToString(), out var area))
                claims = claims.Append(new Claim("area_id", area.ToString()));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
