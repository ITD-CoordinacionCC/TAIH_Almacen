using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class DesabastoTests
{
    [ConReplica]
    public async Task ReabastoSeparaPedidosDeSaldoYConservaUnaPropuestaVigente()
    {
        var escritura = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        var lectura = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        await using var db = NpgsqlDataSource.Create(escritura);
        var id = Guid.NewGuid();
        var clave = id.ToString("N")[..18];
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlmacenLectura"] = lectura,
                ["ConnectionStrings:AlmacenEscritura"] = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR") ?? escritura,
                ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA"
            }));
            host.ConfigureServices(s => s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", o => o.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave }));
        });
        using var cliente = fabrica.CreateClient();
        string reporte = $"/api/reabasto/desabasto?unidad=UNIDAD-PRUEBA&clave={clave}";
        string generar = $"/api/reabasto/propuestas/{clave}?unidad=UNIDAD-PRUEBA&considerarEntradas=true";
        try
        {
            await Ejecutar("""
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,stock_minimo,punto_reorden,stock_maximo)
                    SELECT @id,@clave,'CU-33',id,'PZA',5,10,30 FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(@id,@clave,'CENTRAL');
                INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(@id,@id,8);
                INSERT INTO almacen.entrega_prevista(id,referencia,prevista_para,estado) VALUES(@id,@clave,now(),'PARCIAL');
                INSERT INTO almacen.entrega_prevista_detalle VALUES(@id,@id,14);
                INSERT INTO almacen.recepcion(id,folio,recibido_por,entrega_prevista_id,origen) VALUES(@id,@clave,@id,@id,'DONACION');
                INSERT INTO almacen.movimiento(tipo,articulo_id,ubicacion_id,cantidad,saldo_resultante,referencia_tipo,referencia_id,usuario_id)
                    VALUES('ENTRADA',@id,@id,4,8,'RECEPCION',@id,@id);
                """);
            Assert.Equal(HttpStatusCode.Unauthorized,(await cliente.GetAsync(reporte)).StatusCode);
            var jwt = new JwtSecurityToken("prueba","almacen",[new Claim("sub",id.ToString()),
                new Claim("permiso","almacen.reabasto.leer"),new Claim("permiso","almacen.reabasto.proponer")],
                expires:DateTime.UtcNow.AddMinutes(5),signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
            cliente.DefaultRequestHeaders.Authorization = new("Bearer",new JwtSecurityTokenHandler().WriteToken(jwt));
            Assert.Equal(HttpStatusCode.BadRequest,(await cliente.GetAsync(reporte)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await cliente.GetAsync(reporte.Replace("UNIDAD-PRUEBA","OTRA")+"&considerarEntradas=true")).StatusCode);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var primera = await Esperar(x => x.Esperada == 10);
            Assert.Equal(8m,primera.Libre);
            Assert.Equal(12m,primera.CantidadSugerida);
            Assert.Equal(clave,Assert.Single(primera.EntregasPendientes));
            var sinOrden = Assert.Single((await cliente.GetFromJsonAsync<EvaluacionDesabasto[]>(reporte+"&considerarEntradas=false"))!);
            Assert.Equal(22m,sinOrden.CantidadSugerida);

            var simultaneas = await Task.WhenAll(cliente.PostAsync(generar,null),cliente.PostAsync(generar,null));
            var resultados = await Task.WhenAll(simultaneas.Select(r => r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ResultadoReposicion>()));
            Assert.NotNull(resultados[0]!.AlertaId);
            Assert.Equal(resultados[0],resultados[1]);
            await using (var alerta = db.CreateCommand("""
                SELECT count(*) FROM almacen.alerta_operativa WHERE tipo='DESABASTO' AND clave_evento=@clave
                    AND responsable=@usuario AND resuelta_en IS NULL
                """))
            {
                alerta.Parameters.AddWithValue("clave", resultados[0]!.AlertaId!.Value.ToString());
                alerta.Parameters.AddWithValue("usuario", id);
                Assert.Equal(1L, await alerta.ExecuteScalarAsync());
            }

            await Ejecutar("""
                INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado)
                    VALUES(@id,@clave,@id,'URG',@id,'AUTORIZADA');
                INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada)
                    VALUES(@id,@id,@id,5,5);
                INSERT INTO almacen.reserva_inventario(requisicion_detalle_id,existencia_id,cantidad,creado_por)
                    SELECT @id,id,2,@id FROM almacen.existencia WHERE articulo_id=@id;
                """);
            var conDemanda = await Esperar(x => x.DemandaSinReserva == 3);
            Assert.Equal(6m,conDemanda.Libre);
            Assert.Equal(3m,conDemanda.CoberturaNeta);
            Assert.Equal(17m,conDemanda.CantidadSugerida);
            await Ejecutar("UPDATE almacen.articulo SET stock_maximo=NULL WHERE id=@id");
            var incompleta = await Esperar(x => x.Maximo is null);
            Assert.Null(incompleta.CantidadSugerida);
            await Ejecutar("UPDATE almacen.existencia SET cantidad=60 WHERE articulo_id=@id");
            var recuperada = await cliente.PostAsync(generar,null);
            Assert.False((await recuperada.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ResultadoReposicion>())!.BajoReorden);

            async Task<EvaluacionDesabasto> Esperar(Func<EvaluacionDesabasto,bool> cumple)
            {
                while (true)
                {
                    var filas = await cliente.GetFromJsonAsync<EvaluacionDesabasto[]>(reporte+"&considerarEntradas=true",plazo.Token);
                    var fila = filas!.SingleOrDefault();
                    if (fila is not null && cumple(fila)) return fila;
                    await Task.Delay(100,plazo.Token);
                }
            }
        }
        finally
        {
            await Ejecutar("""
                DELETE FROM almacen.outbox_evento WHERE agregado_tipo='ALERTA_OPERATIVA'
                    AND agregado_id IN (SELECT id FROM almacen.alerta_operativa WHERE creada_por=@id);
                DELETE FROM almacen.alerta_operativa WHERE creada_por=@id;
                DELETE FROM almacen.propuesta_reposicion WHERE articulo_id=@id;
                DELETE FROM almacen.alerta_inventario WHERE articulo_id=@id;
                DELETE FROM almacen.reserva_inventario WHERE requisicion_detalle_id=@id;
                DELETE FROM almacen.requisicion_detalle WHERE id=@id;
                DELETE FROM almacen.requisicion_interna WHERE id=@id;
                DELETE FROM almacen.movimiento WHERE articulo_id=@id;
                DELETE FROM almacen.recepcion WHERE id=@id;
                DELETE FROM almacen.entrega_prevista_detalle WHERE articulo_id=@id;
                DELETE FROM almacen.entrega_prevista WHERE id=@id;
                DELETE FROM almacen.existencia WHERE articulo_id=@id;
                DELETE FROM almacen.ubicacion WHERE id=@id;
                DELETE FROM almacen.articulo WHERE id=@id;
                """);
        }

        async Task Ejecutar(string sql)
        {
            await using var cmd = db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("id",id);
            cmd.Parameters.AddWithValue("clave",clave);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
