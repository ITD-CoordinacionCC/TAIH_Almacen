using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public class ExistenciaTests
{
    [Theory]
    [InlineData(95, 20, 5, 70)]
    [InlineData(20, 4, 3, 13)]
    [InlineData(10, 8, 2, 0)]
    public void LibreDescuentaReservadasYNoSurtibles(int fisico, int reservado, int bloqueado, int esperado)
    {
        var saldo = new Existencia("GASA", null, "A1", fisico, reservado, bloqueado);
        Assert.Equal(esperado, saldo.Libre);
    }
}
