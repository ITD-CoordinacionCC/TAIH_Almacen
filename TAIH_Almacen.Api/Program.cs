using TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters;
using Npgsql;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Consultas;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Planeacion;
using TAIH_Almacen.Api.Servicios;
using TAIH_Almacen.Api.Presenters.CasosUso.Auditoria;
using TAIH_Almacen.Api.Presenters.CasosUso.Contingencia;
using TAIH_Almacen.Api.Presenters.CasosUso.Integraciones;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddPresenters();
builder.Services.AddHttpClient("AvisosAlmacen", c =>
    { c.Timeout = TimeSpan.FromSeconds(5); c.MaxResponseContentBufferSize = 65536; })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHostedService<PublicadorAlertas>();
builder.Services.AddScoped<ILecturaCapacidad,LecturaCapacidad>();
builder.Services.AddScoped<ILecturaDeficit,LecturaDeficit>();
builder.Services.AddScoped<IEscrituraDeficit>(sp => new EscrituraDeficit(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<ILecturaDemanda,LecturaDemanda>();
builder.Services.AddScoped<IEscrituraDemanda>(sp => new EscrituraDemanda(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<ILecturaIntegraciones,LecturaIntegraciones>();
builder.Services.AddScoped(sp => new DespachoIntegraciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("AvisosAlmacen"), grupo =>
    {
        string clave = grupo=="ALERTA_OPERATIVA" ? "Alertas:Webhook" : $"Integraciones:Destinos:{grupo}";
        string? valor = sp.GetRequiredService<IConfiguration>()[clave];
        return Uri.TryCreate(valor,UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https" ? uri : null;
    }));
builder.Services.AddScoped<IReprocesoIntegraciones>(sp => sp.GetRequiredService<DespachoIntegraciones>());
builder.Services.AddScoped<ILecturaAlertas, LecturaAlertas>();
builder.Services.AddScoped<ILecturaBitacora, LecturaBitacora>();
builder.Services.AddScoped<ILecturaContingencia, LecturaContingencia>();
builder.Services.AddScoped<ILecturaFichas, LecturaFichas>();
builder.Services.AddScoped<IEscrituraFichas>(sp =>
    new EscrituraFichas(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IEscrituraContingencia>(sp =>
    new EscrituraContingencia(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IRegistroIncidenciasAuditoria>(sp =>
    new RegistroIncidenciasAuditoria(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IEscrituraAlertas>(sp => new EscrituraAlertas(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ConsultarDisponibilidad", p => p.RequireAuthenticatedUser()
        .RequireClaim("permiso", "almacen.disponibilidad.leer").RequireClaim("area_id"))
    .AddPolicy("ConsultarDemanda", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.demanda.leer"))
    .AddPolicy("ImportarDemanda", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.demanda.importar"))
    .AddPolicy("PublicarDemanda", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.demanda.publicar"))
    .AddPolicy("EvaluarDeficit", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.capacidad.alertar"))
    .AddPolicy("ConsultarCapacidad", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.capacidad.leer"))
    .AddPolicy("SupervisarIntegraciones", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.integraciones.leer"))
    .AddPolicy("ReprocesarIntegraciones", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.integraciones.reprocesar"))
    .AddPolicy("LeerConsumo", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.consumo.leer"))
    .AddPolicy("ConfigurarConsumo", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.consumo.configurar"))
    .AddPolicy("AprobarConsumo", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.consumo.aprobar"))
    .AddPolicy("LeerContingencia", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.contingencia.leer"))
    .AddPolicy("CapturarContingencia", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.contingencia.capturar"))
    .AddPolicy("ConciliarContingencia", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.contingencia.conciliar"))
    .AddPolicy("ConsultarBitacora", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.auditoria.leer"))
    .AddPolicy("ReportarIncidenciaAuditoria", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.auditoria.reportar"))
    .AddPolicy("LeerAlertas", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.alertas.leer"))
    .AddPolicy("GestionarAlertas", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.alertas.gestionar"))
    .AddPolicy("GestionarReabasto", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.reabasto.gestionar"))
    .AddPolicy("ConsultarReabasto", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.reabasto.leer"))
    .AddPolicy("ProponerReabasto", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.reabasto.proponer"));
builder.Services.AddScoped<ILecturaDesabasto, LecturaDesabasto>();
builder.Services.AddScoped<ILecturaSeguimientoReabasto, LecturaSeguimientoReabasto>();
builder.Services.AddScoped<IEscrituraReabasto>(sp => new EscrituraReabasto(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IEscrituraReposicion>(sp => new EscrituraReposicion(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ConsultarKardex", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.kardex.leer"))
    .AddPolicy("ImportarApertura", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.apertura.importar"))
    .AddPolicy("ConfirmarApertura", p => p.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.apertura.confirmar"));
builder.Services.AddScoped<ILecturaKardex, LecturaKardex>();
builder.Services.AddScoped<IEscrituraApertura>(sp =>
    new EscrituraApertura(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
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

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();

public partial class Program
{
    protected Program() { }
}
