using TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters;
using Npgsql;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddPresenters();
builder.Services.AddAuthentication("Bearer").AddJwtBearer();
builder.Services.AddAuthorizationBuilder().AddPolicy("ConsultarInventario",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.inventario.leer"));
builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarUbicaciones",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.ubicaciones.gestionar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarRecepcion",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.recepcion.gestionar"));
builder.Services.AddSingleton(_ =>
{
    var conexion = builder.Configuration.GetConnectionString("AlmacenLectura");
    if (string.IsNullOrWhiteSpace(conexion))
        throw new InvalidOperationException("Configura la conexión AlmacenLectura.");
    return NpgsqlDataSource.Create(conexion);
});
builder.Services.AddScoped<ILecturaInventario>(sp =>
{
    var modelo = builder.Configuration["Inventario:Modelo"] ?? "V2";
    var replica = sp.GetRequiredService<NpgsqlDataSource>();
    if (string.Equals(modelo, "Anterior", StringComparison.OrdinalIgnoreCase)) return new LecturaInventario(replica);
    if (!string.Equals(modelo, "V2", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Modelo de inventario no reconocido.");
    var unidad = builder.Configuration["Inventario:UnidadMedica"];
    if (string.IsNullOrWhiteSpace(unidad))
        throw new InvalidOperationException("Configura Inventario:UnidadMedica para la base v2.");
    return new LecturaInventarioV2(replica, unidad);
});
builder.Services.AddScoped<ILecturaUbicaciones, LecturaUbicaciones>();
builder.Services.AddScoped<ILecturaEntregasPrevistas, LecturaEntregasPrevistas>();
builder.Services.AddScoped<ILecturaRecepciones, LecturaRecepciones>();
builder.Services.AddKeyedSingleton<NpgsqlDataSource>("principal", (sp, key) =>
{
    var conexion = builder.Configuration.GetConnectionString("AlmacenEscritura");
    if (string.IsNullOrWhiteSpace(conexion))
        throw new InvalidOperationException("Configura la conexi?n AlmacenEscritura.");
    return NpgsqlDataSource.Create(conexion);
});
builder.Services.AddScoped<IEscrituraUbicaciones>(sp =>
    new EscrituraUbicaciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddScoped<IEscrituraRecepciones>(sp =>
    new EscrituraRecepciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddScoped<IEscrituraEntregasPrevistas>(sp =>
    new EscrituraEntregasPrevistas(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();

public partial class Program
{
    protected Program() { }
}
