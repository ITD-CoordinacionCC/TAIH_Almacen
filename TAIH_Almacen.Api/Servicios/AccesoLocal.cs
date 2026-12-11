using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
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

    public async Task<IResult> Crear(HttpContext contexto, EndpointDataSource endpoints,
        IAuthorizationPolicyProvider politicas)
    {
        if (contexto.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip))
            return Results.StatusCode(403);
        var permisos = new HashSet<string>();
        var nombres = endpoints.Endpoints.SelectMany(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>())
            .Select(a => a.Policy).OfType<string>().Distinct();
        foreach (var nombre in nombres)
        {
            var politica = await politicas.GetPolicyAsync(nombre);
            foreach (var requisito in politica!.Requirements.OfType<ClaimsAuthorizationRequirement>())
                if (requisito.ClaimType == "permiso")
                    permisos.UnionWith(requisito.AllowedValues ?? []);
        }
        var claims = permisos.Select(p => new Claim("permiso",p)).ToList();
        claims.Add(new Claim("sub",Personal.ToString()));
        claims.Add(new Claim("rol","ALMACEN"));
        var vence = DateTime.UtcNow.AddHours(2);
        var token = new JwtSecurityToken("almacen-desarrollo","almacen-local",claims,
            expires:vence,signingCredentials:new SigningCredentials(llave,SecurityAlgorithms.HmacSha256));
        contexto.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { token=new JwtSecurityTokenHandler().WriteToken(token),
            personalUuid=Personal, vence });
    }
}
