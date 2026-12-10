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
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CapacidadIntegracionesTests
{
    private readonly Guid tipo=Guid.NewGuid(), a=Guid.NewGuid(), b=Guid.NewGuid();
    private readonly SymmetricSecurityKey llave=new(RandomNumberGenerator.GetBytes(32));

    [ConReplica]
    public async Task CapacidadUsaElLimitanteYSeparaContingenciaYCompromisos()
    {
        using var fabrica=Fabrica();
        using var api=fabrica.CreateClient();
        var inicio=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        string ruta=$"/api/capacidad/{tipo}?desde={inicio:yyyy-MM-dd}&hasta={inicio.AddDays(1):yyyy-MM-dd}";
        Assert.Equal(HttpStatusCode.Unauthorized,(await api.GetAsync(ruta)).StatusCode);
        Identificar(api,"almacen.capacidad.leer");
        try
        {
            await Sql("""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES(@t,'CU46','Prueba','URG');
                INSERT INTO almacen.tipo_atencion(id,area_id,clave,nombre) VALUES(@t,@t,'CU46','Prueba');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT x,left(x::text,25),'CU46',c.id,'PZA' FROM unnest(ARRAY[@a,@b]) x
                    CROSS JOIN almacen.categoria c WHERE c.clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen,para_contingencia)
                    VALUES(@a,left(@a::text,25),'CENTRAL',false),(@b,left(@b::text,25),'CENTRAL',true);
                INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad)
                    VALUES(@a,@a,@a,80),(@b,@b,@a,30),(@t,@a,@b,100),(gen_random_uuid(),@b,@b,9);
                """);
            await Esperar(api,ruta,x=>x.GetProperty("motivo").GetString()=="SIN_FICHA_APROBADA");
            await Sql("""
                INSERT INTO almacen.ficha_consumo(id,tipo_atencion_id,unidad_atencion,vigente_desde,creada_por,aprobada_por,aprobada_en)
                    VALUES(@t,@t,'CONSULTA',current_date,@t,@t,now());
                INSERT INTO almacen.ficha_consumo_insumo VALUES(@t,@a,'PZA',2),(@t,@b,'PZA',1);
                INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES(@t,@b,'NO-CUBRE',current_date+1);
                INSERT INTO almacen.existencia(articulo_id,ubicacion_id,lote_id,cantidad) VALUES(@b,@a,@t,90);
                """);
            var baseActual=await Esperar(api,ruta,x=>x.GetProperty("capacidad").ValueKind==JsonValueKind.Number);
            Assert.Equal(30,baseActual.GetProperty("capacidad").GetInt32());
            Assert.Equal(9,baseActual.GetProperty("capacidadContingencia").GetInt32());
            Assert.Equal(b.ToString()[..25],baseActual.GetProperty("limitantes")[0].GetString());
            using var servicio = fabrica.CreateClient();
            var claims = new[] { new Claim("permiso", "almacen.disponibilidad.leer"), new Claim("area_id", tipo.ToString()) };
            var token = new JwtSecurityToken("prueba", "almacen", claims, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
            servicio.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            string RutaServicio(Guid area) => $"/api/servicios/{area}/disponibilidad/{tipo}?desde={inicio:yyyy-MM-dd}&hasta={inicio.AddDays(1):yyyy-MM-dd}";
            Assert.Equal(HttpStatusCode.Forbidden, (await servicio.GetAsync(RutaServicio(b))).StatusCode);
            var inicial = await Esperar(servicio, RutaServicio(tipo), x => x.GetProperty("capacidad").GetInt32() == 30);
            await Sql("""
                INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por,estado)
                    VALUES(@t,left(@t::text,18),@t,'URG',@t,'AUTORIZADA');
                INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada,cantidad_autorizada)
                    VALUES(@t,@t,@b,9,9);
                INSERT INTO almacen.reserva_inventario(requisicion_detalle_id,existencia_id,cantidad,creado_por) VALUES(@t,@b,6,@t);
                INSERT INTO almacen.cuarentena(existencia_id,cantidad,motivo,registrado_por) VALUES(@b,4,'CU46',@t);
                """);
            var ajustado=await Esperar(api,ruta,x=>x.GetProperty("capacidad").GetInt32()==17);
            Assert.Equal(tipo,ajustado.GetProperty("fichaId").GetGuid());
            Assert.Equal(9,ajustado.GetProperty("capacidadContingencia").GetInt32());
            var publicado = await Esperar(servicio, RutaServicio(tipo), x => x.GetProperty("capacidad").GetInt32() == 17);
            Assert.Equal(b.ToString()[..25], publicado.GetProperty("limitantes")[0].GetString());
            Assert.True(publicado.GetProperty("fechaActualizacion").GetDateTimeOffset() >
                inicial.GetProperty("fechaActualizacion").GetDateTimeOffset());
            // La vista usa el día actual. El lote vence mañana y todavía puede usarse hoy.
            Assert.Equal(40m,await Sql("SELECT capacidad_teorica FROM almacen.v_capacidad_atencion WHERE tipo_atencion_id=@t"));
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.cuarentena WHERE existencia_id=@b;
                DELETE FROM almacen.reserva_inventario WHERE requisicion_detalle_id=@t;
                DELETE FROM almacen.requisicion_detalle WHERE id=@t;
                DELETE FROM almacen.requisicion_interna WHERE id=@t;
                DELETE FROM almacen.existencia WHERE articulo_id IN (@a,@b);
                DELETE FROM almacen.lote WHERE id=@t;
                DELETE FROM almacen.ubicacion WHERE id IN (@a,@b);
                DELETE FROM almacen.ficha_consumo_insumo WHERE ficha_id=@t;
                DELETE FROM almacen.ficha_consumo WHERE id=@t;
                DELETE FROM almacen.tipo_atencion WHERE id=@t;
                DELETE FROM almacen.area_ref WHERE area_id=@t;
                DELETE FROM almacen.articulo WHERE id IN (@a,@b);
                """);
        }
    }

    private sealed class DestinoIdempotente : HttpMessageHandler
    {
        public HashSet<Guid> Aplicados { get; } = [];
        public int Llamadas { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var evento=await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var id=evento.GetProperty("id").GetGuid();
            Assert.Equal(id.ToString(),request.Headers.GetValues("Idempotency-Key").Single());
            Llamadas++;
            if (Llamadas==1) return new(HttpStatusCode.UnprocessableEntity);
            Aplicados.Add(id);
            if (Llamadas==2) throw new HttpRequestException("Acuse perdido después de aplicar");
            var respuestaId=Llamadas==3 ? Guid.Empty : id;
            return new(HttpStatusCode.OK) { Content=JsonContent.Create(new { eventoId=respuestaId }) };
        }
    }

    [ConReplica]
    public async Task ReprocesoEscalaRechazoYRecuperaAcuseConUnaSolaAplicacion()
    {
        var destino=new DestinoIdempotente();
        using var fabrica=Fabrica(destino);
        using var api=fabrica.CreateClient();
        var ruta=$"/api/integraciones/{tipo}/reintentos";
        Identificar(api,"almacen.integraciones.leer");
        try
        {
            await Sql("""
                INSERT INTO almacen.outbox_evento(id,agregado_tipo,agregado_id,tipo_evento,payload)
                    VALUES(@t,'REABASTO',@a,'ReabastoSolicitado',jsonb_build_object('folio',@b::text));
                """);
            Assert.Equal(HttpStatusCode.Forbidden,(await api.PostAsync(ruta,null)).StatusCode);
            Identificar(api,"almacen.integraciones.leer","almacen.integraciones.reprocesar");
            async Task<string?> Reintentar()
            {
                using var respuesta=await api.PostAsync(ruta,null);
                return (await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString();
            }
            Assert.Equal("ESCALADO",await Reintentar());
            Assert.Equal("ERROR",await Reintentar());
            Assert.Equal("ERROR",await Reintentar());
            var respuestas=await Task.WhenAll(Reintentar(),Reintentar());
            Assert.All(respuestas,estado=>Assert.Equal("ENTREGADO",estado));
            var filas=await Esperar(api,$"/api/integraciones?folio={b}&estado=ENTREGADO",x=>x.GetArrayLength()==1);
            var evento=filas[0];
            Assert.Equal(4,evento.GetProperty("intentos").GetInt32());
            Assert.Equal(tipo.ToString(),evento.GetProperty("historial")[3].GetProperty("acuse").GetString());
            Assert.Equal(4,destino.Llamadas);
            Assert.Equal(tipo,Assert.Single(destino.Aplicados));
            Assert.Equal(0L,await Sql("SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@a"));
        }
        finally
        {
            await Sql("DELETE FROM almacen.outbox_evento WHERE id=@t");
        }
    }

    private WebApplicationFactory<Program> Fabrica(HttpMessageHandler? destino=null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR"),
                ["Integraciones:Destinos:REABASTO"]="https://destino.invalid/eventos"
            }));
            host.ConfigureServices(s=>
            {
                if (destino is not null) s.AddHttpClient("AvisosAlmacen").ConfigurePrimaryHttpMessageHandler(()=>destino);
                s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>("Bearer",o=>
                    o.TokenValidationParameters=new TokenValidationParameters
                    { ValidIssuer="prueba",ValidAudience="almacen",IssuerSigningKey=llave });
            });
        });

    private void Identificar(HttpClient api,params string[] permisos)
    {
        var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim("sub",tipo.ToString()));
        var token=new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(5),
            signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
        api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
    }

    private static async Task<JsonElement> Esperar(HttpClient api,string ruta,Func<JsonElement,bool> cumple)
    {
        using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var respuesta=await api.GetAsync(ruta,plazo.Token);
            if (respuesta.StatusCode!=HttpStatusCode.NotFound)
            {
                var json=await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(plazo.Token);
                if (cumple(json)) return json;
            }
            await Task.Delay(100,plazo.Token);
        }
    }

    private async Task<object?> Sql(string sql)
    {
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        await using var cmd=db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("a",a);
        cmd.Parameters.AddWithValue("b",b);
        cmd.Parameters.AddWithValue("t",tipo);
        return await cmd.ExecuteScalarAsync();
    }
}
