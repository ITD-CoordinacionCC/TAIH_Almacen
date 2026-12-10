using TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters;
using Npgsql;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;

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
builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarSolicitudes",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.crear"));
builder.Services.AddAuthorizationBuilder().AddPolicy("AutorizarSolicitudes",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.autorizar"));
builder.Services.AddSingleton(_ =>
{
    var conexion = builder.Configuration.GetConnectionString("AlmacenLectura");
    if (string.IsNullOrWhiteSpace(conexion))
        throw new InvalidOperationException("Configura la conexión AlmacenLectura.");
    return NpgsqlDataSource.Create(conexion);
});
builder.Services.AddScoped<ILecturaInventario>(sp =>
{
    var replica = sp.GetRequiredService<NpgsqlDataSource>();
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
builder.Services.AddScoped<IRegistroSolicitudesInsumos>(sp =>
    new RegistroSolicitudesInsumos(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IEvaluacionSolicitudesInsumos>(sp =>
    new EvaluacionSolicitudesInsumos(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ReservarInventario",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.reservar"));
builder.Services.AddScoped<IReservaSolicitud>(sp =>
    new ReservaSolicitud(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();

public partial class Program
{
    protected Program() { }
}
