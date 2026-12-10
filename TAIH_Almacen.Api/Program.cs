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

builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ILecturaFaltantesSolicitud,
    LecturaFaltantesSolicitud>();

builder.Services.AddAuthorizationBuilder().AddPolicy("ConfirmarSalida",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.despachar"));
builder.Services.AddScoped<IConfirmacionSalidaSolicitud>(sp =>
    new ConfirmacionSalidaSolicitud(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddScoped<ICambioReservaSolicitud>(sp =>
    new CambioReservaSolicitud(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ConsultarSeguimientoSolicitud",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso",
        "almacen.solicitudes.seguimiento", "almacen.solicitudes.seguimiento.global"));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ILecturaSeguimientoSolicitud,
    LecturaSeguimientoSolicitud>();

builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ILecturaComprobanteSolicitud,
    LecturaComprobanteSolicitud>();

builder.Services.AddAuthorizationBuilder().AddPolicy("PriorizarReparto",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.priorizar"));
builder.Services.AddScoped<IRepartoExistencias>(sp =>
    new RepartoExistencias(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("RegistrarDevolucion",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.devolver"));
builder.Services.AddScoped<IRegistroDevolucionInterna>(sp =>
    new RegistroDevolucionInterna(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("AutorizarTransferencia",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.transferencias.autorizar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("DespacharTransferencia",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.transferencias.despachar"));
builder.Services.AddScoped<ITransferenciaInterna>(sp =>
    new TransferenciaInterna(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("RecibirTransferencia",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.transferencias.recibir"));
builder.Services.AddScoped<IRecepcionTransferencia>(sp =>
    new RecepcionTransferencia(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ReportarMerma",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.mermas.reportar"));
builder.Services.AddScoped<IRegistroMerma>(sp =>
    new RegistroMerma(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("AutorizarBaja",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.mermas.autorizar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("RegistrarDisposicion",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.mermas.disponer"));
builder.Services.AddScoped<IResolucionMerma>(sp =>
    new ResolucionMerma(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("RetirarLote",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.lotes.retirar"));
builder.Services.AddScoped<IRetiroLote>(sp =>
    new RegistroRetiroLote(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddScoped<ISeguimientoRetiroLote>(sp =>
    new RegistroSeguimientoRetiroLote(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ConfirmarAcuseSalida",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.recibir"));
builder.Services.AddScoped<IAcuseSalida>(sp =>
    new AcuseSalida(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ICatalogoInsumos, CatalogoInsumos>();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();

public partial class Program
{
    protected Program() { }
}
