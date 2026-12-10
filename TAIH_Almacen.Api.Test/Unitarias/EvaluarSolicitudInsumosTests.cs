using TAIH_Almacen.Api.Domain.Politicas;
using TAIH_Almacen.Api.Presenters.CasosUso.Surtimiento.Comandos;
using Xunit;

namespace TAIH_Almacen.Api.Test.Unitarias;

public sealed class EvaluarSolicitudInsumosTests
{
    [Fact]
    public void OchoDeDiezSeAutorizaConMotivoPorElFaltante()
    {
        var partida = new CantidadPartidaEvaluada(10, 8, "Faltan dos piezas");
        Assert.Null(PoliticaAutorizacionSolicitud.Validar([partida]));
    }

    [Fact]
    public void NuncaSeAutorizaMasDeLoSolicitado()
    {
        Assert.NotNull(PoliticaAutorizacionSolicitud.Validar(
            [new CantidadPartidaEvaluada(10, 11, null)]));
    }

    [Fact]
    public void LaReduccionSinMotivoSeRechaza()
    {
        Assert.NotNull(PoliticaAutorizacionSolicitud.Validar(
            [new CantidadPartidaEvaluada(10, 8, null)]));
    }

    [Fact]
    public async Task RechazoSinMotivoNoLlegaALaPersistencia()
    {
        var repositorio = new RepositorioFalso();
        var comando = new EvaluarSolicitudInsumos(Guid.NewGuid(), Guid.NewGuid(),
            DecisionSolicitudInsumos.Rechazar, null, null);

        var resultado = await new EvaluarSolicitudInsumosHandler(repositorio)
            .Handle(comando, CancellationToken.None);

        Assert.Equal(EstadoEvaluacionSolicitud.Invalida, resultado.Estado);
        Assert.Null(repositorio.Recibido);
    }

    [Fact]
    public async Task AprobacionValidaLlegaALaPersistencia()
    {
        var repositorio = new RepositorioFalso();
        var comando = new EvaluarSolicitudInsumos(Guid.NewGuid(), Guid.NewGuid(),
            DecisionSolicitudInsumos.Aprobar, null, [new PartidaEvaluada("GASA", 8, "Faltan dos")]);

        var resultado = await new EvaluarSolicitudInsumosHandler(repositorio)
            .Handle(comando, CancellationToken.None);

        Assert.Equal(EstadoEvaluacionSolicitud.Aplicada, resultado.Estado);
        Assert.Same(comando, repositorio.Recibido);
    }

    private sealed class RepositorioFalso : IEvaluacionSolicitudesInsumos
    {
        public EvaluarSolicitudInsumos? Recibido { get; private set; }

        public Task<ResultadoEvaluacionSolicitud> Evaluar(
            EvaluarSolicitudInsumos comando, CancellationToken cancelacion)
        {
            Recibido = comando;
            return Task.FromResult(new ResultadoEvaluacionSolicitud(EstadoEvaluacionSolicitud.Aplicada));
        }
    }
}
