using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using TAIH_Almacen.Api.Controllers;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public sealed class ConRecepcionV2Attribute : FactAttribute
{
    public ConRecepcionV2Attribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")))
            Skip = "Requiere una base aislada con esquema v2 y migracion 003.";
    }
}

public sealed class RecepcionesHttpTests
{
    [ConRecepcionV2]
    public async Task ValidaYConfirmaUnaSolaVezContraInventarioV2()
    {
        var admin = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ADMIN")!;
        var escritor = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_ESCRITOR")!;
        var lector = Environment.GetEnvironmentVariable("ALMACEN_RECEPCION_TEST_LECTOR") ?? admin;
        await using var db = NpgsqlDataSource.Create(admin);
        var categoria = Guid.NewGuid(); var articulo = Guid.NewGuid(); var ubicacion = Guid.NewGuid();
        var recepcion = Guid.NewGuid(); var detalle = Guid.NewGuid(); var usuario = Guid.NewGuid();
        var operacion = Guid.NewGuid(); var sufijo = Guid.NewGuid().ToString("N");
        await using (var preparar = db.CreateCommand("""
            INSERT INTO almacen.categoria(id,clave,nombre) VALUES (@categoria,@catclave,'Prueba');
            INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote) VALUES (@articulo,@artclave,'Prueba',@categoria,'PZA',true);
            INSERT INTO almacen.ubicacion(id,almacen,clave) VALUES (@ubicacion,'CENTRAL',@ubicacionclave);
            INSERT INTO almacen.recepcion(id,folio,origen,recibido_por) VALUES (@recepcion,@folio,'DONACION',@usuario);
            INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,lote,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
                VALUES (@detalle,@recepcion,@articulo,'PRUEBA',100,0,'CORRECTA',@ubicacion);
            INSERT INTO almacen.lote(articulo_id,lote) VALUES (@articulo,'PRUEBA');
            INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad)
                SELECT @articulo,id,@ubicacion,10 FROM almacen.lote WHERE articulo_id=@articulo AND lote='PRUEBA';
            """))
        {
            preparar.Parameters.AddWithValue("categoria", categoria); preparar.Parameters.AddWithValue("catclave", sufijo[..20]);
            preparar.Parameters.AddWithValue("articulo", articulo); preparar.Parameters.AddWithValue("artclave", sufijo[..30]);
            preparar.Parameters.AddWithValue("ubicacion", ubicacion); preparar.Parameters.AddWithValue("ubicacionclave", sufijo[..30]);
            preparar.Parameters.AddWithValue("recepcion", recepcion); preparar.Parameters.AddWithValue("folio", sufijo[..20]);
            preparar.Parameters.AddWithValue("usuario", usuario); preparar.Parameters.AddWithValue("detalle", detalle);
            await preparar.ExecuteNonQueryAsync();
        }
        var llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:AlmacenLectura"] = lector, ["ConnectionStrings:AlmacenEscritura"] = escritor, ["Inventario:Modelo"] = "V2", ["Inventario:UnidadMedica"] = "UNIDAD-PRUEBA" }));
            host.ConfigureServices(services => services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                "Bearer", options => options.TokenValidationParameters = new TokenValidationParameters
                { ValidIssuer = "prueba", ValidAudience = "almacen", IssuerSigningKey = llave }));
        });
        using var cliente = fabrica.CreateClient();
        var ruta = $"/api/recepciones/{recepcion}";
        var valida = new DatosValidacionRecepcion([new(detalle, 95, 5, 0, "Rechazadas", "Separadas")]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync(ruta + "/comprobante")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PostAsJsonAsync(ruta + "/validacion", valida)).StatusCode);
        var sinIdentidad = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.recepcion.gestionar")],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(sinIdentidad));
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync(ruta + "/comprobante")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsJsonAsync(ruta + "/validacion", valida)).StatusCode);
        var jwt = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.recepcion.gestionar"), new Claim("permiso", "almacen.inventario.leer"), new Claim(JwtRegisteredClaimNames.Sub, usuario.ToString())],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync(ruta + "/comprobante")).StatusCode);
        var incorrecta = valida with { Partidas = [new(detalle, 95, 4, 0, "Rechazadas", "Separadas")] };
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(ruta + "/validacion", incorrecta)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(ruta + "/validacion", valida)).StatusCode);
        var confirma = new DatosConfirmacionRecepcion(operacion);
        var simultaneas = await Task.WhenAll(cliente.PostAsJsonAsync(ruta + "/confirmacion", confirma), cliente.PostAsJsonAsync(ruta + "/confirmacion", confirma));
        Assert.All(simultaneas, respuesta => Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode));
        var otroUsuario = new JwtSecurityToken("prueba", "almacen", [new Claim("permiso", "almacen.recepcion.gestionar"), new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString())],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(llave, SecurityAlgorithms.HmacSha256));
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(otroUsuario));
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(ruta + "/confirmacion", confirma)).StatusCode);
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(ruta + "/confirmacion", confirma with { OperacionId = Guid.NewGuid() })).StatusCode);
        await using var verificar = db.CreateCommand("""
            SELECT e.cantidad, count(m.id), max(m.cantidad)
            FROM almacen.existencia e JOIN almacen.lote l ON l.id=e.lote_id
            JOIN almacen.movimiento m ON m.articulo_id=e.articulo_id AND m.lote_id=e.lote_id AND m.ubicacion_id=e.ubicacion_id
            WHERE e.articulo_id=@articulo AND e.ubicacion_id=@ubicacion AND l.lote='PRUEBA' AND m.referencia_id=@recepcion
            GROUP BY e.cantidad
            """);
        verificar.Parameters.AddWithValue("articulo", articulo); verificar.Parameters.AddWithValue("ubicacion", ubicacion); verificar.Parameters.AddWithValue("recepcion", recepcion);
        await using var filas = await verificar.ExecuteReaderAsync();
        Assert.True(await filas.ReadAsync()); Assert.Equal(105m, filas.GetDecimal(0)); Assert.Equal(1L, filas.GetInt64(1)); Assert.Equal(95m, filas.GetDecimal(2));
        Assert.False(await filas.ReadAsync());
        await filas.DisposeAsync();

        using var plazoComprobante = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        ComprobanteRecepcion? comprobante;
        do
        {
            var respuesta = await cliente.GetAsync(ruta + "/comprobante", plazoComprobante.Token);
            if (respuesta.StatusCode == HttpStatusCode.NotFound)
            {
                comprobante = null;
                await Task.Delay(100, plazoComprobante.Token);
            }
            else
            {
                respuesta.EnsureSuccessStatusCode();
                comprobante = await respuesta.Content.ReadFromJsonAsync<ComprobanteRecepcion>(cancellationToken: plazoComprobante.Token);
            }
        } while (comprobante is null);
        Assert.Equal(recepcion, comprobante.RecepcionId);
        Assert.Equal(sufijo[..20], comprobante.Folio);
        Assert.Equal(operacion, comprobante.OperacionId);
        Assert.Equal(usuario, comprobante.ConfirmadoPor);
        var movimiento = Assert.Single(comprobante.Movimientos);
        Assert.Equal(detalle, movimiento.DetalleId);
        Assert.Equal(articulo, movimiento.ArticuloId);
        Assert.Equal(ubicacion, movimiento.UbicacionId);
        Assert.NotNull(movimiento.LoteId);
        Assert.Equal(95m, movimiento.Cantidad);
        Assert.Equal(105m, movimiento.SaldoResultante);
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync(ruta + "/confirmacion", confirma)).StatusCode);
        var repetido = await cliente.GetFromJsonAsync<ComprobanteRecepcion>(ruta + "/comprobante", plazoComprobante.Token);
        Assert.NotNull(repetido);
        Assert.Equal(comprobante.Folio, repetido.Folio);
        Assert.Equal(comprobante.OperacionId, repetido.OperacionId);
        Assert.Equal(comprobante.ConfirmadoEn, repetido.ConfirmadoEn);
        Assert.Equal(movimiento, Assert.Single(repetido.Movimientos));

        // El segundo detalle falla dentro de la confirmacion, despues de procesar el primero.
        var segundaRecepcion = Guid.NewGuid(); var detallePrimero = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var detalleSegundo = Guid.Parse("00000000-0000-0000-0000-000000000002");
        await using (var prepararFallo = db.CreateCommand("""
            INSERT INTO almacen.recepcion(id,folio,origen,recibido_por) VALUES (@r,@folio,'DONACION',@usuario);
            INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,lote,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
            VALUES (@d1,@r,@a,'PRUEBA',7,0,'CORRECTA',@u), (@d2,@r,@a,NULL,8,0,'CORRECTA',@u);
            """))
        {
            prepararFallo.Parameters.AddWithValue("r", segundaRecepcion); prepararFallo.Parameters.AddWithValue("folio", segundaRecepcion.ToString()[..20]);
            prepararFallo.Parameters.AddWithValue("usuario", usuario); prepararFallo.Parameters.AddWithValue("d1", detallePrimero);
            prepararFallo.Parameters.AddWithValue("d2", detalleSegundo); prepararFallo.Parameters.AddWithValue("a", articulo); prepararFallo.Parameters.AddWithValue("u", ubicacion);
            await prepararFallo.ExecuteNonQueryAsync();
        }
        var segundaRuta = $"/api/recepciones/{segundaRecepcion}";
        var validaDos = new DatosValidacionRecepcion([new(detallePrimero,7,0,0,null,null),new(detalleSegundo,8,0,0,null,null)]);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(segundaRuta + "/validacion", validaDos)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(segundaRuta + "/confirmacion", new DatosConfirmacionRecepcion(Guid.NewGuid()))).StatusCode);
        await using var verificarFallo = db.CreateCommand("""
            SELECT (SELECT cantidad FROM almacen.existencia WHERE articulo_id=@a AND ubicacion_id=@u),
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r),
                   (SELECT count(*) FROM almacen.recepcion_confirmacion WHERE recepcion_id=@r)
            """);
        verificarFallo.Parameters.AddWithValue("a", articulo); verificarFallo.Parameters.AddWithValue("u", ubicacion); verificarFallo.Parameters.AddWithValue("r", segundaRecepcion);
        await using var filasFallo = await verificarFallo.ExecuteReaderAsync();
        Assert.True(await filasFallo.ReadAsync()); Assert.Equal(105m, filasFallo.GetDecimal(0)); Assert.Equal(0L, filasFallo.GetInt64(1)); Assert.Equal(0L, filasFallo.GetInt64(2));
        await filasFallo.DisposeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync(segundaRuta + "/comprobante")).StatusCode);

        var proveedor = Guid.NewGuid();
        await using (var crearProveedor = db.CreateCommand("INSERT INTO almacen.proveedor(id,razon_social) VALUES (@id,'Proveedor de prueba')"))
        {
            crearProveedor.Parameters.AddWithValue("id", proveedor);
            await crearProveedor.ExecuteNonQueryAsync();
        }
        var nueva = new DatosRecepcion(Guid.NewGuid().ToString()[..20], proveedor, "REMISION-TEST", null, null,
            [new DatosPartidaRecepcion(articulo, "PRUEBA", null, 100, "CORRECTA", ubicacion, null, true)]);
        var captura = await cliente.PostAsJsonAsync("/api/recepciones", nueva);
        Assert.Equal(HttpStatusCode.Created, captura.StatusCode);
        var json = await captura.Content.ReadFromJsonAsync<JsonElement>();
        var recepcionTecnica = json.GetProperty("id").GetGuid();
        var detalleTecnico = json.GetProperty("partidas")[0].GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync("/api/recepciones", nueva)).StatusCode);
        var rutaTecnica = $"/api/recepciones/{recepcionTecnica}";
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(rutaTecnica + "/validacion",
            new DatosValidacionRecepcion([new(detalleTecnico,95,5,0,"Rechazadas","Separadas")]))).StatusCode);
        var opTecnica = new DatosConfirmacionRecepcion(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(rutaTecnica + "/confirmacion", opTecnica)).StatusCode);
        var rutaDictamen = rutaTecnica + $"/partidas/{detalleTecnico}/dictamen";
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(rutaDictamen, new DatosDictamen("ACEPTADA", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(rutaDictamen, new DatosDictamen("RECHAZADA", "No conforme", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(rutaTecnica + "/confirmacion", opTecnica)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(rutaDictamen, new DatosDictamen("ACEPTADA", "Conforme", "EVIDENCIA-TEST"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync(rutaTecnica + "/confirmacion", opTecnica)).StatusCode);
        await using var verificarTecnica = db.CreateCommand("""
            SELECT e.cantidad, d.aceptacion_tecnica, d.dictamen_evidencia, d.dictamen_por,
                   (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=@r AND cantidad=95)
            FROM almacen.existencia e JOIN almacen.recepcion_detalle d ON d.articulo_id=e.articulo_id AND d.ubicacion_destino_id=e.ubicacion_id
            WHERE e.articulo_id=@a AND e.ubicacion_id=@u AND d.id=@d
            """);
        verificarTecnica.Parameters.AddWithValue("r", recepcionTecnica); verificarTecnica.Parameters.AddWithValue("a", articulo);
        verificarTecnica.Parameters.AddWithValue("u", ubicacion); verificarTecnica.Parameters.AddWithValue("d", detalleTecnico);
        await using var tecnica = await verificarTecnica.ExecuteReaderAsync();
        Assert.True(await tecnica.ReadAsync()); Assert.Equal(200m, tecnica.GetDecimal(0)); Assert.Equal("ACEPTADA", tecnica.GetString(1));
        Assert.Equal("EVIDENCIA-TEST", tecnica.GetString(2)); Assert.Equal(usuario, tecnica.GetGuid(3)); Assert.Equal(1L, tecnica.GetInt64(4));
        using var plazoLectura = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        ValidacionRecepcion? consulta;
        do
        {
            var respuesta = await cliente.GetAsync(rutaTecnica + "/validacion", plazoLectura.Token);
            consulta = respuesta.StatusCode == HttpStatusCode.NotFound ? null : await respuesta.Content.ReadFromJsonAsync<ValidacionRecepcion>(cancellationToken: plazoLectura.Token);
            if (consulta is null || !consulta.Confirmada) await Task.Delay(100, plazoLectura.Token);
        } while (consulta is null || !consulta.Confirmada);
        Assert.Equal("ACEPTADA_PARCIAL", consulta.Estado);
        Assert.Equal(usuario, consulta.ValidadaPor);
        var vistaPartida = Assert.Single(consulta.Partidas);
        Assert.Equal(100m, vistaPartida.Recibida); Assert.Equal(95m, vistaPartida.Aceptada);
        Assert.Equal(5m, vistaPartida.Rechazada); Assert.Equal(0m, vistaPartida.Retenida);
        Assert.Equal("Rechazadas", vistaPartida.Motivo); Assert.Equal("Separadas", vistaPartida.Disposicion);
        Assert.Equal("EVIDENCIA-TEST", vistaPartida.DictamenEvidencia);
        Existencia[] inventario;
        do
        {
            inventario = (await cliente.GetFromJsonAsync<Existencia[]>($"/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave={sufijo[..30]}", plazoLectura.Token))!;
            if (inventario.Length == 0 || inventario[0].Fisico != 200m) await Task.Delay(100, plazoLectura.Token);
        } while (inventario.Length == 0 || inventario[0].Fisico != 200m);
        Assert.Equal(200m, Assert.Single(inventario).Libre);

        // Una recepcion completamente retenida sigue en verificacion, no rechazada.
        var retenida = Guid.NewGuid(); var detalleRetenido = Guid.NewGuid();
        await using (var prepararRetenida = db.CreateCommand("""
            INSERT INTO almacen.recepcion(id,folio,origen,recibido_por) VALUES (@r,@folio,'DONACION',@usuario);
            INSERT INTO almacen.recepcion_detalle(id,recepcion_id,articulo_id,lote,cantidad_recibida,cantidad_aceptada,condicion,ubicacion_destino_id)
            VALUES (@d,@r,@a,'PRUEBA',5,0,'CORRECTA',@u)
            """))
        {
            prepararRetenida.Parameters.AddWithValue("r", retenida); prepararRetenida.Parameters.AddWithValue("folio", retenida.ToString()[..20]);
            prepararRetenida.Parameters.AddWithValue("usuario", usuario); prepararRetenida.Parameters.AddWithValue("d", detalleRetenido);
            prepararRetenida.Parameters.AddWithValue("a", articulo); prepararRetenida.Parameters.AddWithValue("u", ubicacion);
            await prepararRetenida.ExecuteNonQueryAsync();
        }
        var rutaRetenida = $"/api/recepciones/{retenida}";
        var validacionRetenida = new DatosValidacionRecepcion([new(detalleRetenido,0,0,5,"Inspeccion","Retenido")]);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync(rutaRetenida + "/validacion", validacionRetenida)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PostAsJsonAsync(rutaRetenida + "/confirmacion", new DatosConfirmacionRecepcion(Guid.NewGuid()))).StatusCode);
        await using var consultarRetenida = db.CreateCommand("SELECT estado FROM almacen.recepcion WHERE id=@id");
        consultarRetenida.Parameters.AddWithValue("id", retenida);
        Assert.Equal("EN_VERIFICACION", await consultarRetenida.ExecuteScalarAsync());
    }
}
