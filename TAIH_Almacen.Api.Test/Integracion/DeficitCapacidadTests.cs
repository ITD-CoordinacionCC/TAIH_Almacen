using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed partial class CapacidadIntegracionesTests
{
    private sealed class CanalTurno : HttpMessageHandler
    {
        public ConcurrentBag<JsonElement> Avisos { get; }=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var cuerpo=await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Avisos.Add(cuerpo.GetProperty("alerta"));
            return new(HttpStatusCode.NoContent);
        }
    }

    [ConReplica]
    public async Task AvisaLaBrechaDeUrgenciasUnaVezPorDestinoYEscalaSoloSinAcuse()
    {
        var canal=new CanalTurno();
        using var baseApi=Fabrica(canal);
        using var fabrica=baseApi.WithWebHostBuilder(host=>host.ConfigureAppConfiguration((_,cfg)=>
            cfg.AddInMemoryCollection(new Dictionary<string,string?> { ["Alertas:Webhook"]="https://turno.invalid/avisos" })));
        using var api=fabrica.CreateClient();
        var fecha=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var query=$"?tipo={tipo}&desde={fecha:yyyy-MM-dd}&hasta={fecha:yyyy-MM-dd}";
        var turno=new DatosTurno(45,"URG-GUARDIA",a,b,tipo,Guid.NewGuid(),15,"MATUTINO");
        var operacion=Guid.NewGuid();
        const string raiz="/api/capacidad/deficit/";
        try
        {
            await Sql("""
                INSERT INTO almacen.area_ref(area_id,clave,nombre,modulo) VALUES(@t,'CU47','Urgencias','URG');
                INSERT INTO almacen.tipo_atencion(id,area_id,clave,nombre) VALUES(@t,@t,'CU47','Guardia');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida)
                    SELECT @a,left(@a::text,25),'CU47',id,'PZA' FROM almacen.categoria WHERE clave='CURACION';
                INSERT INTO almacen.ubicacion(id,clave,almacen,para_contingencia)
                    VALUES(@a,left(@a::text,25),'CENTRAL',false),(@b,left(@b::text,25),'CENTRAL',true);
                INSERT INTO almacen.existencia(articulo_id,ubicacion_id,cantidad) VALUES(@a,@a,30),(@a,@b,9);
                INSERT INTO almacen.ficha_consumo(id,tipo_atencion_id,unidad_atencion,vigente_desde,creada_por,aprobada_por,aprobada_en)
                    VALUES(@t,@t,'EPISODIO',current_date,@t,@t,now());
                INSERT INTO almacen.ficha_consumo_insumo VALUES(@t,@a,'PZA',1);
                INSERT INTO almacen.entrega_prevista(id,referencia,prevista_para) VALUES(@t,@t::text,now()+interval '2 days');
                INSERT INTO almacen.entrega_prevista_detalle VALUES(@t,@a,15);
                """);
            Identificar(api,"almacen.capacidad.leer");
            Assert.Equal(HttpStatusCode.Forbidden,(await api.PutAsJsonAsync(raiz+operacion+query,turno)).StatusCode);
            Identificar(api,"almacen.capacidad.leer","almacen.capacidad.alertar","almacen.alertas.gestionar","almacen.integraciones.reprocesar");
            Assert.Equal(HttpStatusCode.BadRequest,(await api.PutAsJsonAsync(raiz+operacion+query,turno with {FuentePronostico=null})).StatusCode);
            var ids=await Task.WhenAll(Evaluar(operacion,turno),Evaluar(operacion,turno),Evaluar(Guid.NewGuid(),turno));
            Assert.Single(ids.Distinct());
            Assert.Equal(HttpStatusCode.Conflict,(await api.PutAsJsonAsync(raiz+operacion+query,turno with { DemandaPrevista=44 })).StatusCode);
            var ficha=await Esperar(api,raiz+ids[0],x=>x.GetProperty("avisos").GetArrayLength()==3);
            var resultado=ficha.GetProperty("resultado");
            Assert.Equal("DEFICIT",resultado.GetProperty("estado").GetString());
            Assert.Equal(15,resultado.GetProperty("brecha").GetInt32());
            Assert.Equal(9m,resultado.GetProperty("limitantes")[0].GetProperty("saldoAlternativo").GetDecimal());
            Assert.Equal(JsonValueKind.String,resultado.GetProperty("limitantes")[0].GetProperty("fechaEstimadaReposicion").ValueKind);
            var avisos=ficha.GetProperty("avisos").EnumerateArray().ToArray();
            Assert.Equal(new[]{"ABASTO","ALMACEN","JEFATURA_SERVICIO"},avisos.Select(x=>x.GetProperty("destino").GetString()));
            var jefatura=avisos.Single(x=>x.GetProperty("destino").GetString()=="JEFATURA_SERVICIO").GetProperty("id").GetGuid();
            (await api.PutAsync($"/api/alertas/{jefatura}/acuse",null)).EnsureSuccessStatusCode();
            await Sql("""
                UPDATE almacen.alerta_operativa SET escalar_en=now()-interval '1 second' WHERE ambito=@t::text AND tipo='CAPACIDAD';
                SELECT almacen.escalar_alertas();
                """);
            var escalada=await Esperar(api,raiz+ids[0],x=>x.GetProperty("avisos").EnumerateArray()
                .Count(y=>y.GetProperty("escaladaEn").ValueKind==JsonValueKind.String)==2);
            var reconocida=escalada.GetProperty("avisos").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==jefatura);
            Assert.Equal(JsonValueKind.Null,reconocida.GetProperty("escaladaEn").ValueKind);
            var mensajes=(Guid[])(await Sql("""
                SELECT array_agg(o.id) FROM almacen.outbox_evento o JOIN almacen.alerta_operativa a ON a.id=o.agregado_id
                WHERE a.tipo='CAPACIDAD' AND a.ambito=@t::text
                """))!;
            Assert.Equal(5,mensajes.Length);
            foreach (var mensaje in mensajes)
                (await api.PostAsync($"/api/integraciones/{mensaje}/reintentos",null)).EnsureSuccessStatusCode();
            var enviados=canal.Avisos.Where(x=>x.TryGetProperty("evaluacion_id",out var e) && e.ValueKind==JsonValueKind.String &&
                e.GetGuid()==ids[0]).ToArray();
            Assert.Equal(5,enviados.Length);
            Assert.Equal(2,enviados.Count(x=>x.GetProperty("destinatarioId").GetGuid()==turno.EscalarA));
            Assert.All(new[]{a,b,tipo},id=>Assert.Contains(enviados,x=>x.GetProperty("destinatarioId").GetGuid()==id));
            var otraGuardia=await Evaluar(Guid.NewGuid(),turno with { ClaveTurno="VESPERTINO",DemandaPrevista=25 });
            await Esperar(api,raiz+otraGuardia,x=>x.GetProperty("vigente").GetBoolean());
            Assert.True((await api.GetFromJsonAsync<JsonElement>(raiz+ids[0])).GetProperty("vigente").GetBoolean());
            var cubierta=await Evaluar(Guid.NewGuid(),turno with { DemandaPrevista=20 });
            var sinAvisos=await Esperar(api,raiz+cubierta,x=>x.GetProperty("resultado").GetProperty("estado").GetString()=="CUBIERTA");
            Assert.Equal(0,sinAvisos.GetProperty("avisos").GetArrayLength());
            var sinPronostico=turno with { DemandaPrevista=null,FuentePronostico=null };
            var incierta=await Evaluar(Guid.NewGuid(),sinPronostico);
            var sinDato=await Esperar(api,raiz+incierta,x=>x.GetProperty("resultado").GetProperty("estado").GetString()=="INCIERTA");
            Assert.Equal(JsonValueKind.Null,sinDato.GetProperty("resultado").GetProperty("brecha").ValueKind);
            await Sql("UPDATE almacen.existencia SET cantidad=0 WHERE articulo_id=@a AND ubicacion_id=@a");
            var quiebre=await Evaluar(Guid.NewGuid(),sinPronostico);
            await Esperar(api,raiz+quiebre,x=>x.GetProperty("resultado").GetProperty("estado").GetString()=="QUIEBRE");
        }
        finally
        {
            await Sql("""
                DELETE FROM almacen.outbox_evento WHERE agregado_id IN (SELECT id FROM almacen.alerta_operativa WHERE tipo='CAPACIDAD' AND ambito=@t::text);
                DELETE FROM almacen.alerta_operativa WHERE tipo='CAPACIDAD' AND ambito=@t::text;
                DELETE FROM almacen.operacion_deficit WHERE evaluacion_id IN (SELECT id FROM almacen.evaluacion_deficit WHERE tipo_id=@t);
                DELETE FROM almacen.evaluacion_deficit WHERE tipo_id=@t;
                DELETE FROM almacen.entrega_prevista_detalle WHERE entrega_id=@t;
                DELETE FROM almacen.entrega_prevista WHERE id=@t;
                DELETE FROM almacen.existencia WHERE articulo_id=@a;
                DELETE FROM almacen.ubicacion WHERE id IN (@a,@b);
                DELETE FROM almacen.ficha_consumo_insumo WHERE ficha_id=@t;
                DELETE FROM almacen.ficha_consumo WHERE id=@t;
                DELETE FROM almacen.tipo_atencion WHERE id=@t;
                DELETE FROM almacen.area_ref WHERE area_id=@t;
                DELETE FROM almacen.articulo WHERE id=@a;
                """);
        }

        async Task<Guid> Evaluar(Guid op,DatosTurno entrada)
        {
            using var respuesta=await api.PutAsJsonAsync(raiz+op+query,entrada);
            return (await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
    }
}
