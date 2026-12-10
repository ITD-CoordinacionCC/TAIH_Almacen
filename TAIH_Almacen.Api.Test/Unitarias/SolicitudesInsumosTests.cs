using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public sealed class SolicitudesInsumosTests
{
    private const string Articulo = "GASA-001";

    private static RecibirSolicitudInsumos Solicitud(IReadOnlyList<PartidaSolicitud>? partidas = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), "PISOS", Guid.NewGuid(), "NORMAL",
        partidas ?? [new PartidaSolicitud(Articulo, 2)]);

    [Fact]
    public async Task SolicitudValidaSeEnviaAlRegistro()
    {
        var registro = new RegistroFalso();
        var solicitud = Solicitud();

        var resultado = await new RecibirSolicitudInsumosHandler(registro).Handle(solicitud, CancellationToken.None);

        Assert.Equal(EstadoSolicitudInsumos.Creada, resultado.Estado);
        Assert.Same(solicitud, registro.Recibida);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    public async Task CantidadInvalidaNoLlegaAlRegistro(decimal cantidad)
    {
        var registro = new RegistroFalso();

        var resultado = await new RecibirSolicitudInsumosHandler(registro).Handle(
            Solicitud([new PartidaSolicitud(Articulo, cantidad)]), CancellationToken.None);

        Assert.Equal(EstadoSolicitudInsumos.Invalida, resultado.Estado);
        Assert.Null(registro.Recibida);
    }

    [Fact]
    public async Task ArticuloDuplicadoSeRechaza()
    {
        var registro = new RegistroFalso();

        var resultado = await new RecibirSolicitudInsumosHandler(registro).Handle(
            Solicitud([new PartidaSolicitud(Articulo, 2), new PartidaSolicitud(Articulo, 3)]),
            CancellationToken.None);

        Assert.Equal(EstadoSolicitudInsumos.Invalida, resultado.Estado);
        Assert.Null(registro.Recibida);
    }

    [Fact]
    public async Task ReenvioConservaElResultadoDelRegistro()
    {
        var registro = new RegistroFalso
        {
            Respuesta = new(EstadoSolicitudInsumos.Existente, Guid.NewGuid(), "SOL123")
        };

        var resultado = await new RecibirSolicitudInsumosHandler(registro).Handle(
            Solicitud(), CancellationToken.None);

        Assert.Equal(EstadoSolicitudInsumos.Existente, resultado.Estado);
        Assert.Equal("SOL123", resultado.Folio);
    }

    private sealed class RegistroFalso : IRegistroSolicitudesInsumos
    {
        public RecibirSolicitudInsumos? Recibida { get; private set; }
        public ResultadoSolicitudInsumos Respuesta { get; init; } =
            new(EstadoSolicitudInsumos.Creada, Guid.NewGuid(), "SOL123");

        public Task<ResultadoSolicitudInsumos> Registrar(
            RecibirSolicitudInsumos solicitud, CancellationToken cancelacion)
        {
            Recibida = solicitud;
            return Task.FromResult(Respuesta);
        }
    }
}
