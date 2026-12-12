using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace TAIH_Almacen.Api.Servicios;

public sealed class AccesoLocal
{
    private readonly SymmetricSecurityKey llave = new(RandomNumberGenerator.GetBytes(32));
    public static readonly Guid Personal = Guid.Parse("47000000-0000-0000-0000-000000000001");

    public TokenValidationParameters Validacion => new()
    {
        ValidateIssuer = true, ValidIssuer = "almacen-desarrollo",
        ValidateAudience = true, ValidAudience = "almacen-local",
        ValidateIssuerSigningKey = true, IssuerSigningKey = llave,
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(15),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = "sub", RoleClaimType = "rol"
    };

    public Task<IResult> Crear(HttpContext contexto, IConfiguration configuracion)
    {
        if (contexto.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip))
            return Task.FromResult(Results.StatusCode(403));
        var perfil = contexto.Request.Query["perfil"].ToString();
        if (perfil is "piso" or "quirofano")
        {
            var esPiso = perfil == "piso";
            var cliente = esPiso ? "piso" : configuracion["IntegracionQuirofano:Cliente"];
            var modulo = esPiso ? "HOS" : configuracion["IntegracionQuirofano:Modulo"];
            var cuenta = configuracion.GetSection($"Seguridad:CuentasServicio:{cliente}");
            if (!configuracion.GetValue<bool>(esPiso ? "AccesoLocal:PisoTemporal" : "AccesoLocal:QuirofanoTemporal") ||
                string.IsNullOrWhiteSpace(cliente) || string.IsNullOrWhiteSpace(modulo) ||
                cuenta["Modulo"] != modulo || cuenta["ModuloOrigen"] != modulo ||
                !Guid.TryParse(cuenta["AreaId"], out var area) || area == Guid.Empty ||
                !Guid.TryParse(cuenta["SolicitanteId"], out var actor) || actor == Guid.Empty)
                return Task.FromResult<IResult>(Results.BadRequest(new { mensaje = "Perfil local desconocido." }));
            string[] permitidos = esPiso ? new[] { "almacen.solicitudes.crear", "almacen.solicitudes.seguimiento",
                "almacen.catalogo.leer", "almacen.mantenimiento.crear", "almacen.mantenimiento.consultar" }
                : ["almacen.solicitudes.crear", "almacen.solicitudes.seguimiento", "almacen.catalogo.leer"];
            var claimsServicio = (cuenta.GetSection("Permisos").Get<string[]>() ?? [])
                .Intersect(permitidos).Select(p => new Claim("permiso", p)).ToList();
            claimsServicio.AddRange([new("sub", actor.ToString()), new("rol", "SERVICIO"),
                new("modulo", modulo), new("almacen_modulo_origen", modulo),
                new("area_id", area.ToString()), new("almacen_solicitante", actor.ToString())]);
            return Emitir(contexto, claimsServicio, actor);
        }
        if (perfil is not ("" or "supervisor" or "trabajo-social") ||
            (perfil == "trabajo-social" && !configuracion.GetValue<bool>("AccesoLocal:TrabajoSocialTemporal")))
            return Task.FromResult<IResult>(Results.BadRequest(new { mensaje = "Perfil local desconocido." }));
        var esTrabajoSocial = perfil == "trabajo-social";
        var rol = esTrabajoSocial ? "TS_PRUEBA" : perfil == "supervisor" ? "ALM_SUPERVISOR_ALMACEN" : "ALM_ALMACENISTA";
        var permisos = esTrabajoSocial
            ? new[] { "almacen.equipos.solicitar", "almacen.equipos.seguimiento" }
            : configuracion.GetSection($"Seguridad:PermisosPorRol:{rol}").Get<string[]>() ?? [];
        var personal = esTrabajoSocial ? Guid.Parse("55555555-5555-4555-8555-555555555555") : Personal;
        var claims = permisos.Select(p => new Claim("permiso",p)).ToList();
        claims.Add(new Claim("sub",personal.ToString()));
        claims.Add(new Claim("rol",rol));
        claims.Add(new Claim("modulo",esTrabajoSocial ? "TS" : "ALM"));
        if (esTrabajoSocial)
            claims.Add(new Claim("area_id","00000000-0000-4000-8000-000000005110"));
        return Emitir(contexto, claims, personal);
    }

    private Task<IResult> Emitir(HttpContext contexto, IEnumerable<Claim> claims, Guid personal)
    {
        var vence = DateTime.UtcNow.AddHours(2);
        var token = new JwtSecurityToken("almacen-desarrollo","almacen-local",claims,
            expires:vence,signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
        contexto.Response.Headers.CacheControl = "no-store";
        return Task.FromResult<IResult>(Results.Ok(new { token=new JwtSecurityTokenHandler().WriteToken(token),
            personalUuid=personal, vence }));
    }
}
