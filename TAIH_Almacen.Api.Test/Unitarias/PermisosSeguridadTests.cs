using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using TAIH_Almacen.Api.Servicios;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public class PermisosSeguridadTests
{
    [Theory]
    [InlineData("TS", true)]
    [InlineData("HOS", false)]
    public async Task SoloTrabajoSocialObtienePermisosExternosDeEquipoSinOperarInventario(string origen,bool permite)
    {
        const string prefijo="Seguridad:CuentasServicio:cliente-prueba:";
        var cfg=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            [prefijo+"Modulo"]="TS",[prefijo+"ModuloOrigen"]=origen,
            [prefijo+"AreaId"]=Guid.NewGuid().ToString(),[prefijo+"SolicitanteId"]=Guid.NewGuid().ToString(),
            [prefijo+"Permisos:0"]="almacen.equipos.solicitar",[prefijo+"Permisos:1"]="almacen.equipos.seguimiento",
            [prefijo+"Permisos:2"]="almacen.equipos.cancelar",[prefijo+"Permisos:3"]="almacen.equipos.autorizar",
            [prefijo+"Permisos:4"]="almacen.equipos.entregar",[prefijo+"Permisos:5"]="almacen.equipos.devolver",
            [prefijo+"Permisos:6"]="almacen.equipos.seguimiento.global"
        }).Build();
        var p=new ClaimsPrincipal(new ClaimsIdentity([new("iss","hospital-seguridad"),new("rol","SERVICIO"),
            new("modulo","TS"),new("sub","cliente-prueba"),new("client_id","cliente-prueba"),
            new("permiso","almacen.equipos.autorizar")],"Bearer"));
        var r=await new PermisosSeguridad(cfg).TransformAsync(p);
        foreach(var permiso in new[]{"solicitar","seguimiento","cancelar"})
            Assert.Equal(permite,r.HasClaim("permiso","almacen.equipos."+permiso));
        foreach(var permiso in new[]{"autorizar","entregar","devolver","seguimiento.global"})
            Assert.False(r.HasClaim("permiso","almacen.equipos."+permiso));
    }

    [Theory]
    [InlineData("ALM_ALMACENISTA", false)]
    [InlineData("ALM_SUPERVISOR_ALMACEN", true)]
    public async Task AsignaPermisosSegunRol(string rol, bool puedeAutorizar)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Seguridad:PermisosPorRol:ALM_ALMACENISTA:0"] = "almacen.solicitudes.crear",
                ["Seguridad:PermisosPorRol:ALM_SUPERVISOR_ALMACEN:0"] = "almacen.solicitudes.autorizar"
            }).Build();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new("iss", "hospital-seguridad"), new("rol", rol), new("modulo", "ALM"),
             new("permiso", "almacen.solicitudes.autorizar")], "Bearer"));

        var resultado = await new PermisosSeguridad(configuracion).TransformAsync(principal);

        Assert.Equal(puedeAutorizar, resultado.HasClaim("permiso", "almacen.solicitudes.autorizar"));
        Assert.Equal(!puedeAutorizar, resultado.HasClaim("permiso", "almacen.solicitudes.crear"));
    }

    [Theory]
    [InlineData("FAR", true)]
    [InlineData("URG", false)]
    public async Task LimitaLaCuentaDeServicioASuModuloYPermisosExternos(string modulo, bool autorizada)
    {
        var area = Guid.NewGuid().ToString();
        var solicitante = Guid.NewGuid().ToString();
        const string prefijo = "Seguridad:CuentasServicio:farmacia:";
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [prefijo + "Modulo"] = "FAR",
                [prefijo + "ModuloOrigen"] = "FARMACIA",
                [prefijo + "AreaId"] = area,
                [prefijo + "SolicitanteId"] = solicitante,
                [prefijo + "Permisos:0"] = "almacen.solicitudes.crear",
                [prefijo + "Permisos:1"] = "almacen.solicitudes.autorizar"
            }).Build();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new("iss", "hospital-seguridad"), new("rol", "SERVICIO"), new("modulo", modulo),
             new("sub", "farmacia"), new("client_id", "farmacia")], "Bearer"));

        var resultado = await new PermisosSeguridad(configuracion).TransformAsync(principal);

        Assert.Equal(autorizada, resultado.HasClaim("permiso", "almacen.solicitudes.crear"));
        Assert.Equal(autorizada, resultado.HasClaim("area_id", area));
        Assert.Equal(autorizada, resultado.HasClaim("almacen_solicitante", solicitante));
        Assert.Equal(autorizada, resultado.HasClaim("almacen_modulo_origen", "FARMACIA"));
        Assert.False(resultado.HasClaim("permiso", "almacen.solicitudes.autorizar"));
    }
}
