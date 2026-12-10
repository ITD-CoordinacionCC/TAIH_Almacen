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
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class DemandaHistoricaTests
{
    [ConReplica]
    public async Task PublicaUnaVersionYSeparaConsumosAtribuidosDeEstimaciones()
    {
        var tipo=Guid.NewGuid();
        var servicio=Guid.NewGuid();
        var articulo=Guid.NewGuid();
        var evento=Guid.NewGuid();
        var firma=new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica=new WebApplicationFactory<Program>().WithWebHostBuilder(host=>
        {
            host.ConfigureAppConfiguration((_,cfg)=>cfg.AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["ConnectionStrings:AlmacenLectura"]=Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA"),
                ["ConnectionStrings:AlmacenEscritura"]=Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")
            }));
            host.ConfigureServices(s=>s.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>("Bearer",
                o=>o.TokenValidationParameters=new TokenValidationParameters { ValidIssuer="prueba",ValidAudience="almacen",IssuerSigningKey=firma }));
        });
        using var api=fabrica.CreateClient();
        await using var db=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        var datos=new DemandaController.Importacion("Hospital","CONSULTA","CONSULTA-CERRADA-v1","America/Mexico_City",100,70,20,10,
            [new(evento,"DERECHOHABIENTE")]);
        const string periodo="?desde=2025-01-01&hasta=2025-01-31";
        var cobertura=$"/api/demanda/servicios/{servicio}/cobertura"+periodo;
        try
        {
            await Sql("""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES(@s,'CU44','Servicio','URG');
                INSERT INTO almacen.tipo_atencion(id,area_id,clave,nombre) VALUES(@t,@s,'CU49','Consulta');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @a,left(@a::text,25),'CU49',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ficha_consumo(id,tipo_atencion_id,unidad_atencion,vigente_desde,creada_por,aprobada_por,aprobada_en)
                    VALUES(@s,@t,'CONSULTA','2025-01-01',@s,@s,now());
                INSERT INTO almacen.ficha_consumo_insumo VALUES(@s,@a,'PZA',2);
                INSERT INTO almacen.consumo_reportado(id_evento,modulo_origen,area_id,articulo_id,cantidad,ocurrido_en)
                    VALUES(@e,'URG',@s,@a,6,'2025-02-01T02:00:00Z'),(gen_random_uuid(),'URG',@s,@a,200,'2025-01-20T12:00:00Z');
                """);
            Assert.Equal(HttpStatusCode.Unauthorized,(await Importar(1,datos)).StatusCode);
            Identificar("almacen.demanda.importar","almacen.demanda.leer");
            var incompleto=await Id(await Importar(1,datos with { Pendientes=null }));
            var previo=await EsperarCorte(incompleto);
            Assert.Equal("INCOMPLETO",previo.GetProperty("estado").GetString());
            Assert.Equal(JsonValueKind.Null,previo.GetProperty("grupos")[2].GetProperty("cantidad").ValueKind);
            Assert.Equal(HttpStatusCode.Forbidden,(await Publicar(incompleto)).StatusCode);
            Identificar("almacen.demanda.importar","almacen.demanda.leer","almacen.demanda.publicar");
            Assert.Equal(HttpStatusCode.Conflict,(await Publicar(incompleto)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await Importar(2,datos with { TotalInformado=101 })).StatusCode);
            var cargas=await Task.WhenAll(Importar(2,datos),Importar(2,datos));
            var id=await Id(cargas[0]);
            Assert.Equal(id,await Id(cargas[1]));
            Assert.Equal(HttpStatusCode.Conflict,(await Importar(2,datos with { Derechohabientes=69,Pendientes=11 })).StatusCode);
            Assert.Equal(id,await Id(await Publicar(id)));
            Assert.Equal(id,await Id(await Publicar(id)));
            var reporte=await EsperarVigente(id);
            var grupos=reporte.GetProperty("grupos");
            Assert.Equal(new decimal[]{70,20,10},grupos.EnumerateArray().Select(g=>g.GetProperty("porcentajeDemanda").GetDecimal()));
            Assert.Equal(6m,grupos[0].GetProperty("consumoRealAtribuido")[0].GetProperty("cantidad").GetDecimal());
            Assert.Equal(140m,grupos[0].GetProperty("consumoEstimadoPorFicha")[0].GetProperty("cantidad").GetDecimal());
            Assert.Equal(JsonValueKind.Null,grupos[1].GetProperty("consumoRealAtribuido").ValueKind);
            var correccion=await Id(await Importar(3,datos with { Derechohabientes=68,Pendientes=12 }));
            Assert.Equal(id,(await EsperarVigente(id)).GetProperty("id").GetGuid());
            Assert.Equal(correccion,await Id(await Publicar(correccion)));
            Assert.Equal(12,(await EsperarVigente(correccion)).GetProperty("grupos")[2].GetProperty("cantidad").GetInt32());
            Assert.Equal(70,(await EsperarCorte(id)).GetProperty("grupos")[0].GetProperty("cantidad").GetInt32());
            var incompatible=await Id(await Importar(4,datos with { Unidad="EPISODIO" }));
            Assert.Equal(HttpStatusCode.Conflict,(await Publicar(incompatible)).StatusCode);
            var ajeno=await Id(await Importar(5,datos with { Vinculos=[new(Guid.NewGuid(),"PENDIENTE")] }));
            Assert.Equal(HttpStatusCode.Conflict,(await Publicar(ajeno)).StatusCode);
            Assert.Equal(correccion,(await EsperarVigente(correccion)).GetProperty("id").GetGuid());
            string febrero="?desde=2025-02-01&hasta=2025-02-28";
            var sinDemanda=await Id(await Importar(1,datos with { TotalInformado=0,Derechohabientes=0,NoDerechohabientes=0,Pendientes=0,Vinculos=[] },febrero));
            (await Publicar(sinDemanda)).EnsureSuccessStatusCode();
            var sinBase=await EsperarCorte(sinDemanda);
            Assert.Equal(JsonValueKind.Null,sinBase.GetProperty("grupos")[0].GetProperty("porcentajeDemanda").ValueKind);
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.consumo_atribuido WHERE articulo_id=@a;
                DELETE FROM almacen.corte_demanda WHERE tipo_atencion_id=@t;
                DELETE FROM almacen.demanda_atencion WHERE tipo_atencion_id=@t;
                DELETE FROM almacen.consumo_reportado WHERE articulo_id=@a;
                DELETE FROM almacen.ficha_consumo_insumo WHERE ficha_id=@s;
                DELETE FROM almacen.ficha_consumo WHERE id=@s;
                DELETE FROM almacen.tipo_atencion WHERE id=@t;
                DELETE FROM almacen.area_ref WHERE area_id=@s;
                DELETE FROM almacen.articulo WHERE id=@a;
                """);
        }

        Task<HttpResponseMessage> Importar(int version,DemandaController.Importacion cuerpo,string fechas=periodo) =>
            api.PutAsJsonAsync($"/api/demanda/tipos/{tipo}/versiones/{version}"+fechas,cuerpo);
        Task<HttpResponseMessage> Publicar(Guid id) => api.PutAsync($"/api/demanda/cortes/{id}/publicacion",null);
        static async Task<Guid> Id(HttpResponseMessage respuesta) =>
            (await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        async Task<JsonElement> EsperarCorte(Guid id)
        {
            using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                using var respuesta=await api.GetAsync($"/api/demanda/cortes/{id}",plazo.Token);
                if (respuesta.StatusCode!=HttpStatusCode.NotFound)
                    return await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(plazo.Token);
                await Task.Delay(100,plazo.Token);
            }
        }
        async Task<JsonElement> EsperarVigente(Guid id)
        {
            using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                var filas=await api.GetFromJsonAsync<JsonElement[]>(cobertura,plazo.Token);
                if (filas is [var fila] && fila.GetProperty("id").GetGuid()==id) return fila;
                await Task.Delay(100,plazo.Token);
            }
        }
        void Identificar(params string[] permisos)
        {
            var claims=permisos.Select(p=>new Claim("permiso",p)).Append(new Claim("sub",servicio.ToString()));
            var token=new JwtSecurityToken("prueba","almacen",claims,expires:DateTime.UtcNow.AddMinutes(5),
                signingCredentials:new SigningCredentials(firma,SecurityAlgorithms.HmacSha256));
            api.DefaultRequestHeaders.Authorization=new("Bearer",new JwtSecurityTokenHandler().WriteToken(token));
        }
        async Task Sql(string sql)
        {
            await using var cmd=db.CreateCommand(sql);
            cmd.Parameters.AddWithValue("s",servicio);
            cmd.Parameters.AddWithValue("t",tipo);
            cmd.Parameters.AddWithValue("a",articulo);
            cmd.Parameters.AddWithValue("e",evento);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
