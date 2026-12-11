using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace TAIH_Almacen.Api.Servicios;

public sealed class PermisosSeguridad(IConfiguration configuracion) : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identidad ||
            !identidad.HasClaim("iss", "hospital-seguridad"))
            return Task.FromResult(principal);

        var claims = new ClaimsIdentity(identidad);
        var resultado = new ClaimsPrincipal(new[] { claims });
        foreach (var claim in claims.Claims.Where(c => c.Type is "permiso" or "area_id" or "almacen_solicitante" or "almacen_modulo_origen").ToArray())
            claims.RemoveClaim(claim);

        if (claims.HasClaim("rol", "SERVICIO"))
        {
            var cliente = claims.FindFirst("client_id")?.Value;
            var cuenta = configuracion.GetSection($"Seguridad:CuentasServicio:{cliente}");
            var modulo = cuenta["Modulo"];
            if (string.IsNullOrWhiteSpace(cliente) || !claims.HasClaim("sub", cliente) ||
                string.IsNullOrWhiteSpace(modulo) || !claims.HasClaim("modulo", modulo) ||
                !Guid.TryParse(cuenta["AreaId"], out var area) || area == Guid.Empty ||
                !Guid.TryParse(cuenta["SolicitanteId"], out var solicitante) || solicitante == Guid.Empty)
                return Task.FromResult(resultado);

            claims.AddClaim(new Claim("almacen_modulo_origen", cuenta["ModuloOrigen"] ?? modulo));
            claims.AddClaim(new Claim("area_id", area.ToString()));
            claims.AddClaim(new Claim("almacen_solicitante", solicitante.ToString()));
            var permisosExternos = new[]
            {
                "almacen.solicitudes.crear", "almacen.solicitudes.seguimiento",
                "almacen.solicitudes.recibir", "almacen.catalogo.leer", "almacen.disponibilidad.leer",
                "almacen.mantenimiento.crear", "almacen.mantenimiento.consultar"
            };
            foreach (var permiso in (cuenta.GetSection("Permisos").Get<string[]>() ?? []).Intersect(permisosExternos))
                claims.AddClaim(new Claim("permiso", permiso));

            // Solo la cuenta configurada para TS puede gestionar sus prestamos.
            // No concederle autorizacion, entrega, devolucion ni consulta global.
            if ((cuenta["ModuloOrigen"] ?? modulo) == "TS")
                foreach (var permiso in (cuenta.GetSection("Permisos").Get<string[]>() ?? [])
                    .Intersect(new[] { "almacen.equipos.solicitar", "almacen.equipos.seguimiento", "almacen.equipos.cancelar" }))
                    claims.AddClaim(new Claim("permiso", permiso));

            return Task.FromResult(resultado);
        }

        if (!claims.HasClaim("modulo", "ALM"))
            return Task.FromResult(resultado);

        var permisos = claims.FindAll("rol")
            .Where(rol => rol.Value.StartsWith("ALM_", StringComparison.Ordinal))
            .SelectMany(rol => configuracion.GetSection($"Seguridad:PermisosPorRol:{rol.Value}").Get<string[]>() ?? [])
            .Distinct(StringComparer.Ordinal).ToArray();
        foreach (var permiso in permisos)
            claims.AddClaim(new Claim("permiso", permiso));

        return Task.FromResult(resultado);
    }
}
