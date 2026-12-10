using Npgsql;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;
using TAIH_Almacen.Api.Infraestructura.PostgreSql.Lectura;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Comandos;
using TAIH_Almacen.Api.Presenters.CasosUso.Inventario.Consultas;
using Xunit;

namespace TAIH_Almacen.Api.Test.Integracion;

public class EntregasPrevistasLecturaReplicaTests
{
    [ConReplicaV2]
    public async Task LectorPuedeConsultarEntregaYPartidasReplicadas()
    {
        await using var principal = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_ESCRITURA")!);
        await using var replica = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ALMACEN_TEST_LECTURA")!);
        var articulo = Guid.NewGuid();
        var referencia = articulo.ToString("N")[..20];
        try
        {
            await using var insertar = principal.CreateCommand("""
                INSERT INTO almacen.articulo (id, clave, nombre, categoria_id, unidad_medida)
                SELECT @id, @clave, 'Prueba CU-03', id, 'PZA' FROM almacen.categoria WHERE clave='CURACION'
                """);
            insertar.Parameters.AddWithValue("id", articulo);
            insertar.Parameters.AddWithValue("clave", referencia);
            await insertar.ExecuteNonQueryAsync();

            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var escritura = new EscrituraEntregasPrevistas(principal);
            var creada = await escritura.Registrar(new RegistrarEntregaPrevista(referencia, null,
                DateTimeOffset.UtcNow, [new PartidaPrevista(articulo, 5m)]), plazo.Token);
            Assert.True(creada.Creada);
            var lectura = new LecturaEntregasPrevistas(replica);
            var consulta = new ConsultarEntregaPrevista(referencia);
            EntregaPrevista? entrega;
            while ((entrega = await lectura.Consultar(consulta, plazo.Token)) is null)
                await Task.Delay(100, plazo.Token);
            Assert.Equal(creada.Id, entrega.Id);
            Assert.Equal(new DetalleEntregaPrevista(articulo, 5m, 0m), Assert.Single(entrega.Partidas));
        }
        finally
        {
            await using var limpiar = principal.CreateCommand("""
                DELETE FROM almacen.entrega_prevista_detalle WHERE articulo_id=@id;
                DELETE FROM almacen.entrega_prevista WHERE referencia=@clave;
                DELETE FROM almacen.articulo WHERE id=@id;
                """);
            limpiar.Parameters.AddWithValue("id", articulo);
            limpiar.Parameters.AddWithValue("clave", referencia);
            await limpiar.ExecuteNonQueryAsync();
        }
    }
}
