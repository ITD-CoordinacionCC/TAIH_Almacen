using TAIH_Almacen.Api.Infraestructura.PostgreSql;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario;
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
builder.Services.AddAuthorizationBuilder().AddPolicy("RevisarEquipoDevuelto",p=>p.RequireAuthenticatedUser()
    .RequireRole("ALM_SUPERVISOR_ALMACEN").RequireClaim("modulo","ALM").RequireClaim("permiso","almacen.equipos.revisar"));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Equipos.IRevisionesEquipo>(sp=>
    new RevisionesEquipo(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("SolicitarEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.solicitar"))
    .AddPolicy("ConsultarEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.seguimiento","almacen.equipos.seguimiento.global"))
    .AddPolicy("AutorizarEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.autorizar"))
    .AddPolicy("EntregarEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.entregar"))
    .AddPolicy("DevolverEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.devolver"))
    .AddPolicy("CancelarEquipo",p=>p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.equipos.cancelar"));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Equipos.IPrestamosEquipo>(sp=>
    new PrestamosEquipo(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Equipos.ILecturaBandejaEquipos>(sp=>
    new LecturaBandejaEquipos(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddControllers(options => options.Filters.Add<IdentificadoresRegistro>());
builder.Services.AddRazorPages().AddApplicationPart(typeof(TAIH_Almacen.Web.Campo).Assembly);
builder.Services.AddHostedService<EvaluadorInsumosUrgencias>();
builder.Services.AddScoped<IAlertasUrgencias>(sp => new AlertasUrgencias(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSwaggerGen(options =>
    {
        var bearer = new Microsoft.OpenApi.Models.OpenApiSecurityScheme
        {
            Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT"
        };
        options.AddSecurityDefinition("Bearer", bearer);
        options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
        {
            [new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer"
                }
            }] = Array.Empty<string>()
        });
    });
}
builder.Services.AddPresenters();
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.IReportesMantenimiento>(sp =>
    new ReportesMantenimiento(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("RegistrarFallaPiso", policy => policy.RequireRole("SERVICIO")
        .RequireClaim("modulo", "HOS").RequireClaim("almacen_modulo_origen", "HOS")
        .RequireClaim("permiso", "almacen.mantenimiento.crear"))
    .AddPolicy("ConsultarFallaPiso", policy => policy.RequireRole("SERVICIO")
        .RequireClaim("modulo", "HOS").RequireClaim("almacen_modulo_origen", "HOS")
        .RequireClaim("permiso", "almacen.mantenimiento.consultar"))
    .AddPolicy("ResolverFallaPiso", policy => policy.RequireRole("ALM_SUPERVISOR_ALMACEN")
        .RequireClaim("modulo", "ALM").RequireClaim("permiso", "almacen.mantenimiento.resolver"));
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
    .AddPolicy("ConsultarAlertasUrgencias", p => p.RequireAuthenticatedUser()
        .RequireClaim("modulo", "URG").RequireRole("SERVICIO", "URG_ENFERMERO", "URG_MEDICO"))
    .AddPolicy("AcusarAlertasUrgencias", p => p.RequireAuthenticatedUser()
        .RequireClaim("modulo", "URG").RequireRole("URG_ENFERMERO", "URG_MEDICO")
        .RequireAssertion(c => !c.User.IsInRole("SERVICIO")))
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
var accesoLocal = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("AccesoLocal:Habilitado");
var emisorLocal = new AccesoLocal();
builder.Services.AddTransient<Microsoft.AspNetCore.Authentication.IClaimsTransformation, PermisosSeguridad>();
builder.Services.AddAuthentication("Bearer").AddJwtBearer(opciones =>
{
    if (accesoLocal)
    {
        opciones.MapInboundClaims = false;
        opciones.TokenValidationParameters = emisorLocal.Validacion;
        return;
    }
    var seguridad = builder.Configuration["Seguridad:Url"];
    if (string.IsNullOrWhiteSpace(seguridad))
        return;

    opciones.Authority = seguridad;
    opciones.Audience = "hospital-api";
    opciones.MapInboundClaims = false;
    opciones.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    opciones.TokenValidationParameters.ValidIssuer = "hospital-seguridad";
    opciones.TokenValidationParameters.ValidAlgorithms = ["RS256"];
    opciones.TokenValidationParameters.RoleClaimType = "rol";
    opciones.TokenValidationParameters.NameClaimType = "sub";
    opciones.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
});
builder.Services.AddAuthorizationBuilder().AddPolicy("ConsultarInventario",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.inventario.leer"));
builder.Services.AddAuthorizationBuilder().AddPolicy("BuscarCatalogoInventario",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso",
        "almacen.inventario.leer", "almacen.catalogo.leer", "almacen.solicitudes.crear"));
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
builder.Services.AddScoped<IEstadoUbicacion>(sp =>
    new EscrituraUbicaciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IConfiguracionUbicacion>(sp =>
    new EscrituraUbicaciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IAlternativasUbicacion, LecturaUbicaciones>();

builder.Services.AddScoped<IEscrituraRecepciones>(sp =>
    new EscrituraRecepciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddScoped<IEscrituraEntregasPrevistas>(sp =>
    new EscrituraEntregasPrevistas(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IRegistroSolicitudesInsumos>(sp =>
    new RegistroSolicitudesInsumos(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddScoped<IEvaluacionSolicitudesInsumos>(sp =>
    new EvaluacionSolicitudesInsumos(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ReubicarExistencias",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.inventario.reubicar"));
builder.Services.AddScoped<IReubicaciones>(sp =>
    new EscrituraReubicaciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("InspeccionarResguardo",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.resguardo.inspeccionar"));
builder.Services.AddScoped<IInspecciones>(sp => new InspeccionesResguardo(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"), sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarCuarentena",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.cuarentena.gestionar"));
builder.Services.AddScoped<ICuarentenas>(sp => new EscrituraCuarentenas(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("EvaluarCaducidades",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.caducidad.evaluar"));
builder.Services.AddScoped<IEvaluacionCaducidad>(sp => new EvaluacionCaducidad(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
if (builder.Configuration.GetValue<bool>("Caducidades:EvaluacionAutomatica"))
    builder.Services.AddHostedService<TAIH_Almacen.Api.VigilanciaCaducidades>();

builder.Services.AddScoped<ISeleccionRotacion, SeleccionRotacion>();

builder.Services.AddAuthorizationBuilder().AddPolicy("AprobarRotacion", p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.rotacion.aprobar"));
builder.Services.AddScoped<IExcepcionesRotacion>(sp => new ExcepcionesRotacion(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));
builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarTramitesCaducidad",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.caducidad.tramitar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("AutorizarTramitesCaducidad",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.caducidad.autorizar"));
builder.Services.AddScoped<ITramitesCaducidad>(sp => new TramitesCaducidad(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("PlanificarInventario",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.inventario.planificar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("AbrirInventario",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.inventario.abrir"));
builder.Services.AddScoped<IInventariosFisicos>(sp => new InventariosFisicos(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("CapturarInventario",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.inventario.contar"));
builder.Services.AddScoped<ICapturasFisicas>(sp => new CapturasFisicas(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("InvestigarConteo",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.inventario.investigar"));
builder.Services.AddScoped<IInvestigacionesConteo>(sp => new InvestigacionesConteo(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("AutorizarCierreInventario",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.inventario.autorizar"));
builder.Services.AddScoped<ICierresInventario>(sp => new CierresInventario(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));

builder.Services.AddAuthorizationBuilder().AddPolicy("RevisarOrigenRecepcion",
    p => p.RequireAuthenticatedUser().RequireClaim("permiso","almacen.recepcion.origenes.autorizar"));
builder.Services.AddScoped<IOrigenesRecepcion>(sp => new OrigenesRecepcion(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddScoped<IExcepcionesEntrega>(sp => new ExcepcionesEntrega(
    sp.GetRequiredKeyedService<NpgsqlDataSource>("principal"),sp.GetRequiredService<NpgsqlDataSource>()));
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
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ILecturaBandejaSolicitudes,
    LecturaBandejaSolicitudes>();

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

builder.Services.AddExceptionHandler<TAIH_Almacen.Api.ConflictosInventarioHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddAuthorizationBuilder().AddPolicy("GestionarSustitucion",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.sustituciones.gestionar"));
builder.Services.AddAuthorizationBuilder().AddPolicy("DictaminarSustitucion",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.sustituciones.dictaminar"));
builder.Services.AddScoped<ISustituciones>(sp =>
    new Sustituciones(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("CerrarFaltante",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.solicitudes.cerrar-faltante"));
builder.Services.AddScoped<ICierreFaltanteSolicitud>(sp =>
    new CierreFaltanteSolicitud(sp.GetRequiredKeyedService<NpgsqlDataSource>("principal")));

builder.Services.AddAuthorizationBuilder().AddPolicy("ConsultarArticuloCatalogo",
    policy => policy.RequireAuthenticatedUser().RequireClaim("permiso", "almacen.catalogo.leer"));
builder.Services.AddScoped<TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Consultas.ILecturaArticuloCatalogo,
    LecturaArticuloCatalogo>();

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/salud", () => Results.Ok(new { estado = "disponible" })).AllowAnonymous();
app.MapControllers();
app.MapRazorPages();
if (accesoLocal)
    app.MapPost("/desarrollo/acceso", emisorLocal.Crear);
await app.RunAsync();

public partial class Program
{
    protected Program() { }
}
