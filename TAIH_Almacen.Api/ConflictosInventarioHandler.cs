using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace TAIH_Almacen.Api;

public sealed class ConflictosInventarioHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext contexto,Exception error,CancellationToken ct)
    {
        if(error is not PostgresException pg || pg.SqlState is not ("P0001" or "55P03" or "40P01" or "40001")) return false;
        contexto.Response.StatusCode=StatusCodes.Status409Conflict;
        await contexto.Response.WriteAsJsonAsync(new { mensaje=pg.SqlState=="P0001" ? pg.MessageText :
            "El inventario cambio durante la operacion. Consulte su estado y reintente." },ct);
        return true;
    }
}
