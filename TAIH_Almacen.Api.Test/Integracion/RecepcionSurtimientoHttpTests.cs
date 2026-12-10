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
    public sealed class Identidad(IOptionsMonitor<AuthenticationSchemeOptions> opciones,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones,logger,encoder)
    {
        internal static readonly Guid Usuario=Guid.NewGuid();
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var permisos=new[]{"almacen.recepcion.gestionar","almacen.recepcion.origenes.autorizar",
                "almacen.transferencias.autorizar","almacen.transferencias.despachar","almacen.transferencias.recibir",
                "almacen.solicitudes.reservar","almacen.solicitudes.despachar","almacen.lotes.retirar"};
            var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim(ClaimTypes.NameIdentifier,Usuario.ToString()));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
