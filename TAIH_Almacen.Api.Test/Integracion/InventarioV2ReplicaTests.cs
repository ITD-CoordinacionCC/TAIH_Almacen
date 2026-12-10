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
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class InventarioV2ReplicaTests
{
    [ConReplicaV2]
    public async Task ConsultaSaldosDeV2EnReplicaPorUnidadYAlmacen()
    {
        var escritura = Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!;
        var lectura = Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!;
        await using var principal = NpgsqlDataSource.Create(escritura);
        await using var replica = NpgsqlDataSource.Create(lectura);
        await using var modo = replica.CreateCommand("SELECT pg_is_in_recovery()");
        Assert.Equal(true, await modo.ExecuteScalarAsync());
        var sufijo = Guid.NewGuid().ToString("N");
        var cat = Guid.NewGuid(); var art = Guid.NewGuid(); var inactivo = Guid.NewGuid(); var caducado = Guid.NewGuid(); var lote = Guid.NewGuid();
        var central = Guid.NewGuid(); var sub = Guid.NewGuid(); var ex1 = Guid.NewGuid(); var ex2 = Guid.NewGuid(); var ex3 = Guid.NewGuid();
        var ex4 = Guid.NewGuid();
        var req = Guid.NewGuid(); var detalle = Guid.NewGuid(); var actor = Guid.NewGuid();
        var clave = sufijo[..30]; var claveInactivo = "I" + sufijo[..29]; var claveCaducado = "V" + sufijo[..29];
        try
        {
            await using var crear = principal.CreateCommand("""
                INSERT INTO almacen.categoria(id,clave,nombre) VALUES (@cat,@catclave,'Prueba');
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,activo) VALUES
                  (@art,@clave,'Prueba',@cat,'PZA',true),(@inactivo,@clave_inactivo,'Prueba',@cat,'PZA',false);
                INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote,controla_caducidad)
                  VALUES (@caducado,@clave_caducado,'Prueba',@cat,'PZA',true,true);
                INSERT INTO almacen.lote(id,articulo_id,lote,caducidad) VALUES (@lote,@caducado,'LOTE-VENCIDO',current_date-1);
                INSERT INTO almacen.ubicacion(id,almacen,clave) VALUES (@central,'CENTRAL',@uc),(@sub,'SUBALMACEN',@us);
                INSERT INTO almacen.existencia(id,articulo_id,ubicacion_id,cantidad) VALUES
                  (@ex1,@art,@central,20),(@ex2,@art,@sub,5),(@ex3,@inactivo,@central,10);
                INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES (@ex4,@caducado,@lote,@central,7);
                INSERT INTO almacen.requisicion_interna(id,folio,area_solicitante_id,modulo_origen,solicitado_por)
                  VALUES (@req,@folio,@actor,'PISO',@actor);
                INSERT INTO almacen.requisicion_detalle(id,requisicion_id,articulo_id,cantidad_solicitada)
                  VALUES (@detalle,@req,@art,4);
                INSERT INTO almacen.reserva_inventario(requisicion_detalle_id,existencia_id,cantidad,creado_por)
                  VALUES (@detalle,@ex1,4,@actor);
                INSERT INTO almacen.cuarentena(existencia_id,cantidad,motivo,registrado_por)
                  VALUES (@ex1,3,'Prueba',@actor);
                """);
            crear.Parameters.AddWithValue("cat",cat); crear.Parameters.AddWithValue("catclave",sufijo[..20]);
            crear.Parameters.AddWithValue("art",art); crear.Parameters.AddWithValue("inactivo",inactivo);
            crear.Parameters.AddWithValue("caducado",caducado); crear.Parameters.AddWithValue("clave_caducado",claveCaducado); crear.Parameters.AddWithValue("lote",lote); crear.Parameters.AddWithValue("ex4",ex4);
            crear.Parameters.AddWithValue("clave",clave); crear.Parameters.AddWithValue("clave_inactivo",claveInactivo);
            crear.Parameters.AddWithValue("central",central); crear.Parameters.AddWithValue("sub",sub);
            crear.Parameters.AddWithValue("uc","C"+sufijo[..20]); crear.Parameters.AddWithValue("us","S"+sufijo[..20]);
            crear.Parameters.AddWithValue("ex1",ex1); crear.Parameters.AddWithValue("ex2",ex2); crear.Parameters.AddWithValue("ex3",ex3);
            crear.Parameters.AddWithValue("req",req); crear.Parameters.AddWithValue("folio",sufijo[..20]);
            crear.Parameters.AddWithValue("actor",actor); crear.Parameters.AddWithValue("detalle",detalle);
            await crear.ExecuteNonQueryAsync();
            var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
            using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                { ["ConnectionStrings:AlmacenLectura"] = lectura, ["Inventario:Modelo"] = "V2", ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA" }));
                host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                    "Bearer", options => options.TokenValidationParameters = new TokenValidationParameters
                    { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave }));
            });
            using var cliente = fabrica.CreateClient();
            var ruta = $"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={clave}";
            Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync(ruta)).StatusCode);
            var token = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.inventario.leer")],
                expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
            cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync(ruta.Replace("UNIDAD-PRUEBA", "OTRA-UNIDAD"))).StatusCode);
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Existencia[] filas;
            do
            {
                filas = (await cliente.GetFromJsonAsync<Existencia[]>(ruta, plazo.Token))!;
                if (filas.Length == 0) await Task.Delay(100, plazo.Token);
            } while (filas.Length == 0);
            var saldo = Assert.Single(filas);
            Assert.Null(saldo.Lote); Assert.Equal(20m, saldo.Fisico); Assert.Equal(4m, saldo.Reservado);
            Assert.Equal(3m, saldo.Retenido); Assert.Equal(3m, saldo.NoSurtible); Assert.Equal(13m, saldo.Libre);
            Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&estado=Libre"))!);
            Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&estado=Reservado"))!);
            Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&estado=NoSurtible"))!);
            Assert.Empty((await cliente.GetFromJsonAsync<Existencia[]>(ruta + "&lote=OTRO"))!);
            var bloqueado = Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>($"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={claveInactivo}"))!);
            Assert.Equal(0m, bloqueado.Libre); Assert.Equal(10m, bloqueado.NoSurtible);
            var vencido = Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>($"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={claveCaducado}&lote=LOTE-VENCIDO&estado=NoSurtible"))!);
            Assert.Equal(7m, vencido.Fisico); Assert.Equal(0m, vencido.Libre); Assert.Equal(7m, vencido.OtrosNoSurtibles);
            var otroAlmacen = Assert.Single((await cliente.GetFromJsonAsync<Existencia[]>(ruta.Replace("CENTRAL", "SUBALMACEN")))!);
            Assert.Equal(5m, otroAlmacen.Libre);
        }
        finally
        {
            await using var limpiar = principal.CreateCommand("""
                DELETE FROM almacen.cuarentena WHERE existencia_id IN (@ex1,@ex2,@ex3);
                DELETE FROM almacen.reserva_inventario WHERE existencia_id IN (@ex1,@ex2,@ex3);
                DELETE FROM almacen.requisicion_detalle WHERE id=@detalle;
                DELETE FROM almacen.requisicion_interna WHERE id=@req;
                DELETE FROM almacen.existencia WHERE id IN (@ex1,@ex2,@ex3,@ex4);
                DELETE FROM almacen.lote WHERE id=@lote;
                DELETE FROM almacen.ubicacion WHERE id IN (@central,@sub);
                DELETE FROM almacen.articulo WHERE id IN (@art,@inactivo,@caducado);
                DELETE FROM almacen.categoria WHERE id=@cat;
                """);
            limpiar.Parameters.AddWithValue("ex4",ex4); limpiar.Parameters.AddWithValue("lote",lote); limpiar.Parameters.AddWithValue("caducado",caducado);
            limpiar.Parameters.AddWithValue("ex1",ex1); limpiar.Parameters.AddWithValue("ex2",ex2); limpiar.Parameters.AddWithValue("ex3",ex3);
            limpiar.Parameters.AddWithValue("detalle",detalle); limpiar.Parameters.AddWithValue("req",req);
            limpiar.Parameters.AddWithValue("central",central); limpiar.Parameters.AddWithValue("sub",sub);
            limpiar.Parameters.AddWithValue("art",art); limpiar.Parameters.AddWithValue("inactivo",inactivo); limpiar.Parameters.AddWithValue("cat",cat);
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
