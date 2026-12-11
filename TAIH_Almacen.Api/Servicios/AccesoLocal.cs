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
        if (perfil is not ("" or "supervisor"))
            return Task.FromResult<IResult>(Results.BadRequest(new { mensaje = "Perfil local desconocido." }));
        var rol = perfil == "supervisor" ? "ALM_SUPERVISOR_ALMACEN" : "ALM_ALMACENISTA";
        var permisos = configuracion.GetSection($"Seguridad:PermisosPorRol:{rol}").Get<string[]>() ?? [];
        var claims = permisos.Select(p => new Claim("permiso",p)).ToList();
        claims.Add(new Claim("sub",Personal.ToString()));
        claims.Add(new Claim("rol",rol));
        claims.Add(new Claim("modulo","ALM"));
        var vence = DateTime.UtcNow.AddHours(2);
        var token = new JwtSecurityToken("almacen-desarrollo","almacen-local",claims,
            expires:vence,signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
        contexto.Response.Headers.CacheControl = "no-store";
        return Task.FromResult<IResult>(Results.Ok(new { token=new JwtSecurityTokenHandler().WriteToken(token),
            personalUuid=Personal, vence }));
    }
}
