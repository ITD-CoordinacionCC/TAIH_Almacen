using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using TAIH_Almacen.Api.Controllers;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class SeguimientoReabastoTests
{
    [ConReplica]
    public async Task SolicitudIdempotenteEscalaFaltantesYSeCierraConLasEntradasDeCu04()
    {
        var admin = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        await using var db = NpgsqlDataSource.Create(admin);
        var id = Guid.NewGuid();
        var clave = id.ToString("N")[..16];
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR") ?? admin,
                ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA"
            }));
            host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave }));
        });
        using var cliente = fabrica.CreateClient();
        const string unidad = "?unidad=UNIDAD-PRUEBA";
        const string solicitudes = "/api/reabasto/solicitudes";
        var cuerpo = new SolicitudesReabastoController.Solicitud("Compras",DateTimeOffset.UtcNow.AddHours(1));
        try
        {
            await Sql("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,punto_reorden,stock_maximo)
                    SELECT @id,@clave,'CU-34',id,'PZA',10,20 FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@id,@clave,'CENTRAL');
                INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(@id,@id,8);
                INSERT INTO almacen.proveedor(id,razon_social) VALUES(@id,'Proveedor de prueba');
                """);
            Assert.Equal(HttpStatusCode.Unauthorized,(await cliente.PutAsJsonAsync($"{solicitudes}/por-propuesta/{id}{unidad}",cuerpo)).StatusCode);
            string[] permisos = ["almacen.reabasto.proponer","almacen.reabasto.gestionar","almacen.reabasto.leer","almacen.recepcion.gestionar"];
            var claims = permisos.Select(p => new Claim("permiso",p)).Append(new Claim("sub",id.ToString()));
            var jwt = new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(10),
                signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
            cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
            string generar = $"/api/reabasto/propuestas/{clave}{unidad}&considerarEntradas=true";
            var propuesta = await (await cliente.PostAsync(generar,null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ResultadoReposicion>();
            Assert.Equal(12m,propuesta!.CantidadSugerida);
            var solicitar = $"{solicitudes}/por-propuesta/{propuesta.AlertaId}{unidad}";
            var reintentos = await Task.WhenAll(cliente.PutAsJsonAsync(solicitar,cuerpo),cliente.PutAsJsonAsync(solicitar,cuerpo));
            var folios = await Task.WhenAll(reintentos.Select(async x =>
                (await x.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folio").GetString()));
            Assert.Equal(folios[0],folios[1]);
            var folio = folios[0]!;
            var ruta = $"{solicitudes}/{folio}";
            Assert.Equal(HttpStatusCode.Conflict,(await cliente.PutAsJsonAsync(solicitar,cuerpo with { Canal = "otro" })).StatusCode);
            Assert.Equal(1L,await Sql("SELECT count(*) FROM almacen.outbox_evento WHERE tipo_evento='ReabastoSolicitado' AND payload->>'folio'=@folio",folio));
            var sinRespuesta = new SolicitudesReabastoController.Respuesta("SIN_RESPUESTA",null,null,"Plazo vencido");
            Assert.Equal(HttpStatusCode.Conflict,(await Responder(sinRespuesta)).StatusCode);
            await Sql("UPDATE almacen.solicitud_reabasto SET limite_respuesta=now()-interval '1 minute' WHERE propuesta_id=@propuesta",
                propuesta:propuesta.AlertaId);
            (await Responder(sinRespuesta)).EnsureSuccessStatusCode();
            (await Responder(new("RECHAZADA","EXT-1",null,"Proveedor sin disponibilidad"))).EnsureSuccessStatusCode();
            var parcial = new SolicitudesReabastoController.Respuesta("CONFIRMADA","EXT-2",5,null);
            var operacion = Guid.NewGuid();
            (await Responder(parcial,operacion)).EnsureSuccessStatusCode();
            (await Responder(parcial,operacion)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict,(await Responder(parcial with { CantidadConfirmada=8 },operacion)).StatusCode);
            Assert.Equal(1L,await Sql("""
                SELECT count(*) FROM almacen.outbox_evento WHERE tipo_evento='FaltanteReabastoEscalado'
                    AND payload->>'folio'=@folio AND (payload->>'faltante')::numeric=7
                """,folio));
            var ficha = await Esperar("CONFIRMACION_PARCIAL");
            Assert.Equal(3,ficha.Historial.GetArrayLength());
            Assert.Equal(8m,ficha.Respaldo.GetProperty("libre").GetDecimal());
            Assert.Equal(12m,ficha.Pendiente);
            (await Responder(parcial with { Referencia="EXT-3",CantidadConfirmada=12 })).EnsureSuccessStatusCode();
            await Esperar("CONFIRMADA");
            Assert.Equal(8m,await Saldo());
            await Recibir(5,clave+"A");
            ficha = await Esperar("RECEPCION_PARCIAL");
            Assert.Equal((5m,7m),(ficha.Recibida,ficha.Pendiente));
            Assert.Equal(13m,await Saldo());
            await Recibir(7,clave+"B");
            ficha = await Esperar("RECIBIDA");
            Assert.Equal((12m,0m),(ficha.Recibida,ficha.Pendiente));
            Assert.Equal(new[] { clave+"A",clave+"B" },ficha.Entradas.EnumerateArray().Select(x=>x.GetProperty("folio").GetString()));
            Assert.Equal(20m,await Saldo());
            Assert.Equal("ATENDIDA",await Sql("SELECT estado FROM almacen.requisicion_compra WHERE folio=@folio",folio));
            Assert.Equal(1L,await Sql("SELECT count(*) FROM almacen.bitacora WHERE folio=@folio AND accion='REABASTO_SOLICITADO'",folio));
            Assert.Equal(4L,await Sql("SELECT count(*) FROM almacen.bitacora WHERE folio=@folio AND accion='RESPUESTA_REABASTO'",folio));
            Assert.Equal(2L,await Sql("SELECT count(*) FROM almacen.bitacora WHERE folio_relacionado=@folio AND accion='MOVIMIENTO_CONFIRMADO'",folio));
            Assert.Equal(HttpStatusCode.Conflict,(await Responder(new("CANCELADA",null,null,"Prueba"))).StatusCode);

            // Nueva incidencia: CU-33 cierra la anterior al recuperarse y admite una solicitud distinta.
            (await cliente.PostAsync(generar,null)).EnsureSuccessStatusCode();
            await Sql("UPDATE almacen.existencia SET cantidad=8 WHERE articulo_id=@id");
            var nueva = await (await cliente.PostAsync(generar,null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ResultadoReposicion>();
            var segunda = await cliente.PutAsJsonAsync($"{solicitudes}/por-propuesta/{nueva!.AlertaId}{unidad}",cuerpo);
            var segundoFolio = (await segunda.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folio").GetString();
            ruta = $"{solicitudes}/{segundoFolio}";
            (await Responder(new("CANCELADA",null,null,"Compra retirada"))).EnsureSuccessStatusCode();
            Assert.Equal(0m,(await Esperar("CANCELADA")).Recibida);
            Assert.Equal(HttpStatusCode.Conflict,(await Responder(parcial)).StatusCode);

            // Verificar el nuevo contrato junto al recorrido histórico y usar CU-04 para todas las entradas.
            await Sql("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,punto_reorden,stock_maximo)
                SELECT gen_random_uuid(),@clave||'X','Segundo material',id,'PZA',10,20 FROM almacen.categoria WHERE clave='CURACION';
                """);
            PartidaReabasto[] materiales = [new(clave, 8), new(clave+"X", 6)];
            var enviar = $"{solicitudes}/materiales/{Guid.NewGuid()}{unidad}";
            var solicitudesSimultaneas = await Task.WhenAll(cliente.PutAsJsonAsync(enviar,materiales),cliente.PutAsJsonAsync(enviar,materiales));
            var nuevosFolios = await Task.WhenAll(solicitudesSimultaneas.Select(async r =>
                (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folio").GetString()));
            Assert.Equal(nuevosFolios[0],nuevosFolios[1]);
            Assert.Equal(HttpStatusCode.Conflict,(await cliente.PutAsJsonAsync(enviar,materiales.Take(1))).StatusCode);
            folio=nuevosFolios[0]!;
            Assert.Equal("CONFIRMADA",await Estado());
            Assert.Equal(8m,await Saldo());
            await Recibir(2,clave+"T");
            Assert.Equal("RECEPCION_PARCIAL",await Estado());
            Assert.Equal(10m,await Saldo());

            await Sql("UPDATE almacen.existencia SET cantidad=8 WHERE articulo_id=@id");
            async Task<string> Simular(string escenario) => (string)(await Sql(
                "SELECT almacen.enviar_reabasto_materiales(gen_random_uuid(),@id,@folio,jsonb_build_array("+
                "jsonb_build_object('clave',@clave,'cantidad',8),jsonb_build_object('clave',@clave||'X','cantidad',6)))",escenario))!;
            Task<object?> Estado() => Sql("SELECT estado FROM almacen.seguimiento_materiales WHERE folio=@folio",folio);
            folio=await Simular("RECHAZO");
            Assert.Equal("RECHAZADA",await Estado());
            await Recibir(1,clave+"R",false);
            Assert.Equal(8m,await Saldo());
            folio=await Simular("PARCIAL");
            Assert.Equal("CONFIRMACION_PARCIAL",await Estado());
            Assert.Equal(7m,await Sql("SELECT sum((p->>'confirmada')::numeric) FROM almacen.seguimiento_materiales CROSS JOIN jsonb_array_elements(partidas) p WHERE folio=@folio",folio));
            await Recibir(5,clave+"E",false);
            await Recibir(3,clave+"P");
            Assert.Equal(11m,await Saldo());
            await Recibir(2,clave+"F",false);
            Assert.Equal(11m,await Saldo());

            await Recibir(1,clave+"G");
            var articuloDos=(Guid)(await Sql("SELECT id FROM almacen.articulo WHERE clave=@clave||'X'"))!;
            await Recibir(3,clave+"H",articulo:articuloDos);
            Assert.Equal("RECIBIDA",await Estado());
            using var esperaReplica = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (true)
            {
                using var respuesta = await cliente.GetAsync($"{solicitudes}/{folio}{unidad}",esperaReplica.Token);
                if (respuesta.IsSuccessStatusCode)
                {
                    var json=await respuesta.Content.ReadFromJsonAsync<JsonElement>(esperaReplica.Token);
                    if (json.GetProperty("estado").GetString()=="RECIBIDA")
                    {
                        Assert.Equal("CONFIRMACION_PARCIAL",json.GetProperty("respuesta").GetString());
                        Assert.All(json.GetProperty("partidas").EnumerateArray(),p => Assert.Equal(0m,p.GetProperty("pendiente").GetDecimal()));
                        break;
                    }
                }
                await Task.Delay(75,esperaReplica.Token);
            }

            Task<HttpResponseMessage> Responder(SolicitudesReabastoController.Respuesta respuesta, Guid? operacionId = null) =>
                cliente.PutAsJsonAsync($"{ruta}/respuestas/{operacionId ?? Guid.NewGuid()}{unidad}",respuesta);
            Task<object?> Saldo() => Sql("SELECT sum(cantidad) FROM almacen.existencia WHERE articulo_id=@id");

            async Task<SeguimientoReabasto> Esperar(string estado)
            {
                using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while (true)
                {
                    using var respuesta = await cliente.GetAsync(ruta+unidad,plazo.Token);
                    if (respuesta.StatusCode != HttpStatusCode.NotFound)
                    {
                        var seguimiento = await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SeguimientoReabasto>(plazo.Token);
                        if (seguimiento!.Estado == estado) return seguimiento;
                    }
                    await Task.Delay(75,plazo.Token);
                }
            }

            async Task Recibir(decimal cantidad,string comprobante,bool permitida=true,Guid? articulo=null)
            {
                var registro = new DatosRecepcion(comprobante,id,comprobante,folio,null,
                    [new(articulo??id,null,null,cantidad,"CORRECTA",id,null,false)]);
                using var alta = await cliente.PostAsJsonAsync("/api/recepciones",registro);
                var recibo = await alta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
                string recepcion = "/api/recepciones/"+recibo.GetProperty("id").GetGuid();
                var validacion = new DatosValidacionRecepcion([new(recibo.GetProperty("partidas")[0].GetGuid(),cantidad,0,0,null,null)]);
                (await cliente.PostAsJsonAsync(recepcion+"/validacion",validacion)).EnsureSuccessStatusCode();
                var confirmacion = new DatosConfirmacionRecepcion(Guid.NewGuid());
                var resultado=await cliente.PostAsJsonAsync(recepcion+"/confirmacion",confirmacion);
                if (!permitida)
                {
                    Assert.Equal(HttpStatusCode.Conflict,resultado.StatusCode);
                    return;
                }
                resultado.EnsureSuccessStatusCode();
                (await cliente.PostAsJsonAsync(recepcion+"/confirmacion",confirmacion)).EnsureSuccessStatusCode();
            }
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.outbox_evento WHERE agregado_id IN (SELECT id FROM almacen.requisicion_compra WHERE generada_por=@id);
                DELETE FROM almacen.respuesta_reabasto WHERE usuario=@id;
                DELETE FROM almacen.solicitud_reabasto WHERE propuesta_id IN (SELECT alerta_id FROM almacen.propuesta_reposicion WHERE articulo_id=@id);
                DELETE FROM almacen.requisicion_compra_detalle WHERE requisicion_id IN (SELECT id FROM almacen.requisicion_compra WHERE generada_por=@id);
                DELETE FROM almacen.requisicion_compra WHERE generada_por=@id;
                DELETE FROM almacen.outbox_evento WHERE agregado_tipo='ALERTA_OPERATIVA'
                    AND agregado_id IN (SELECT id FROM almacen.alerta_operativa WHERE creada_por=@id);
                DELETE FROM almacen.alerta_operativa WHERE creada_por=@id;
                DELETE FROM almacen.propuesta_reposicion WHERE articulo_id=@id;
                DELETE FROM almacen.alerta_inventario WHERE articulo_id=@id;
                DELETE FROM almacen.recepcion_confirmacion_movimiento WHERE recepcion_id IN (SELECT id FROM almacen.recepcion WHERE recibido_por=@id);
                DELETE FROM almacen.recepcion_confirmacion WHERE confirmado_por=@id;
                DELETE FROM almacen.movimiento WHERE articulo_id IN (SELECT id FROM almacen.articulo WHERE id=@id OR clave=@clave||'X');
                DELETE FROM almacen.recepcion_detalle WHERE articulo_id IN (SELECT id FROM almacen.articulo WHERE id=@id OR clave=@clave||'X');
                DELETE FROM almacen.recepcion WHERE recibido_por=@id;
                DELETE FROM almacen.proveedor WHERE id=@id;
                DELETE FROM almacen.existencia WHERE articulo_id IN (SELECT id FROM almacen.articulo WHERE id=@id OR clave=@clave||'X');
                DELETE FROM almacen.ubicacion WHERE id=@id;
                DELETE FROM almacen.articulo WHERE id=@id OR clave=@clave||'X';
                """);
        }

        async Task<object?> Sql(string sql,string? folio = null,Guid? propuesta = null)
        {
            await using var cmd = db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("id",id);
            cmd.Parameters.AddWithValue("clave",clave);
            if (folio is not null) cmd.Parameters.AddWithValue("folio",folio);
            if (propuesta.HasValue) cmd.Parameters.AddWithValue("propuesta",propuesta.Value);
            return await cmd.ExecuteScalarAsync();
        }
    }
}
