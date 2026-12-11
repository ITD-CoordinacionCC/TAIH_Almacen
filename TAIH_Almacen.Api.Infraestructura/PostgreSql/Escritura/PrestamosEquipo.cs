using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TAIH_Almacen.Api.Presenters.CasosUso.Equipos;

namespace TAIH_Almacen.Api.Infraestructura.PostgreSql.Escritura;

public sealed class PrestamosEquipo(NpgsqlDataSource principal) : IPrestamosEquipo
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static void Exigir([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool valido,string mensaje,int estado=400)
    { if(!valido) throw new PrestamoEquipoException(mensaje,estado); }
    private static bool Texto(string? valor,int max) => !string.IsNullOrWhiteSpace(valor) && valor.Length<=max;
    private static bool ReceptorValido(ReceptorEquipo? r) => r is not null && Texto(r.Nombre,200) && Texto(r.Relacion,50);
    private static string Serializar<T>(T datos) => JsonSerializer.Serialize(datos,Json);

    // Las consultas de prestamos usan principal para dar seguimiento inmediato a la entrega.
    public async Task<SeguimientoEquipo?> Consultar(string folio,Guid? area,CancellationToken ct)
    {
        await using var cn=await principal.OpenConnectionAsync(ct);
        await using var tx=await cn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var resultado=await Leer(cn,tx,folio,area,ct);
        await tx.CommitAsync(ct);
        return resultado;
    }

    public async Task<CreacionEquipo> Crear(SolicitudEquipo datos,Guid area,Guid actor,CancellationToken ct)
    {
        Exigir(datos is not null && Texto(datos.FolioReferencia,100) && datos.FolioReferencia.StartsWith("TS-",StringComparison.Ordinal)
            && datos.PacienteUuid!=Guid.Empty && datos.FechaRequerida!=default
            && datos.IndicacionClinica is not null && datos.IndicacionClinica.PersonalUuid!=Guid.Empty
            && Texto(datos.IndicacionClinica.Referencia,200) && ReceptorValido(datos.ReceptorPrevisto)
            && datos.Partidas is {Count:>0 and <=20},"Indica referencia TS-, paciente, fecha, indicacion, receptor y partidas validas.");
        Exigir(datos!.Partidas.All(x=>x is not null && Texto(x.ClaveEquipo,30) && x.Cantidad is >=1 and <=100)
            && datos.Partidas.Select(x=>x.ClaveEquipo).Distinct().Count()==datos.Partidas.Count,"Claves unicas y cantidades enteras entre 1 y 100.");
        var original=Serializar(datos with {Partidas=datos.Partidas.OrderBy(x=>x.ClaveEquipo,StringComparer.Ordinal).ToArray()});
        await using var cn=await principal.OpenConnectionAsync(ct);
        await using var tx=await cn.BeginTransactionAsync(ct);
        await Ejecutar(cn,tx,"SELECT pg_advisory_xact_lock(hashtextextended(@k,0))",ct,("k",area+":"+datos.FolioReferencia));
        await using(var q=Comando(cn,tx,"SELECT folio,datos_originales=@datos::jsonb FROM almacen.solicitud_equipo WHERE area_id=@area AND folio_referencia=@ref",
            ("datos",original),("area",area),("ref",datos.FolioReferencia)))
        {
            string? existente=null;
            await using(var r=await q.ExecuteReaderAsync(ct))
            { if(await r.ReadAsync(ct)) { existente=r.GetString(0); Exigir(r.GetBoolean(1),"La referencia ya existe con datos diferentes.",409); } }
            if(existente is not null)
            {
                var previa=(await Leer(cn,tx,existente,area,ct))!;
                await tx.CommitAsync(ct);return new(previa,false);
            }
        }
        var habilitada=await Escalar(cn,tx,"SELECT area_id FROM almacen.area_ref WHERE area_id=@area AND modulo='TS' AND activo FOR SHARE",ct,("area",area));
        Exigir(habilitada is Guid,"Area de Trabajo Social no habilitada.",422);
        var id=(Guid)(await Escalar(cn,tx,"SELECT gen_random_uuid()",ct))!;
        var folio="EQ-"+id.ToString("N").ToUpperInvariant();
        await Ejecutar(cn,tx,"""
            INSERT INTO almacen.solicitud_equipo(id,folio,area_id,folio_referencia,paciente_uuid,solicitado_por,fecha_requerida,datos_originales)
            VALUES(@id,@folio,@area,@ref,@paciente,@actor,@fecha,@datos::jsonb)
            """,ct,("id",id),("folio",folio),("area",area),("ref",datos.FolioReferencia),("paciente",datos.PacienteUuid),
            ("actor",actor),("fecha",datos.FechaRequerida.ToUniversalTime()),("datos",original));
        foreach(var p in datos.Partidas)
        {
            var art=await Escalar(cn,tx,"SELECT id FROM almacen.articulo WHERE clave=@clave AND tipo='EQUIPO' AND activo FOR SHARE",ct,("clave",p.ClaveEquipo));
            Exigir(art is Guid,"La clave no es un equipo activo: "+p.ClaveEquipo,422);
            await Ejecutar(cn,tx,"INSERT INTO almacen.solicitud_equipo_partida(solicitud_id,articulo_id,solicitada) VALUES(@s,@a,@n)",ct,("s",id),("a",art!),("n",p.Cantidad));
        }
        await Auditar(cn,tx,id,actor,"SOLICITADO",ct);
        var respuesta=(await Leer(cn,tx,folio,area,ct))!;
        await tx.CommitAsync(ct);return new(respuesta,true);
    }

    public Task<SeguimientoEquipo> Evaluar(string folio,EvaluacionEquipo datos,Guid actor,CancellationToken ct)
    {
        Exigir(datos is not null && datos.OperacionId!=Guid.Empty && datos.Decision is "APROBAR" or "RECHAZAR"
            && Texto(datos.Motivo,500) && datos.Partidas is not null,"Indica operacion, decision, motivo y partidas.");
        Exigir(datos!.Partidas.All(p=>p is not null && Texto(p.ClaveEquipo,30) && p.Cantidad is >=0 and <=100)
            && datos.Partidas.Select(p=>p.ClaveEquipo).Distinct().Count()==datos.Partidas.Count,"Partidas de autorizacion invalidas.");
        return Operar(folio,datos.OperacionId,"EVALUACION",datos,null,actor,async(cn,tx,s)=>
        {
            Exigir(s.Estado is "SOLICITADO" or "AUTORIZADO" or "ENTREGADO_PARCIAL" or "DEVUELTO_PARCIAL","La solicitud no admite autorizacion.",409);
            var solicitante=await Escalar(cn,tx,"SELECT solicitado_por FROM almacen.solicitud_equipo WHERE id=@s",ct,("s",s.SolicitudId));
            Exigir(!Equals(solicitante,actor),"El solicitante no puede autorizar su propia solicitud.",409);
            var aprobar=datos.Decision=="APROBAR";
            Exigir(aprobar || s.Estado=="SOLICITADO","Solo se rechaza una solicitud sin autorizacion previa.",409);
            Exigir(aprobar ? datos.Partidas.Count==s.Partidas.Count && datos.Partidas.Any(p=>p.Cantidad>0) : datos.Partidas.Count==0,
                "Aprobar requiere todas las partidas y alguna cantidad positiva; rechazar requiere partidas vacias.");
            foreach(var p in datos.Partidas.OrderBy(p=>p.ClaveEquipo,StringComparer.Ordinal))
            {
                var partida=s.Partidas.SingleOrDefault(x=>x.ClaveEquipo==p.ClaveEquipo);
                Exigir(partida is not null && p.Cantidad<=partida.Solicitada && p.Cantidad>=partida.Autorizada,"La autorizacion excede lo solicitado o reduce una cantidad ya autorizada.");
                var ids=new List<Guid>();
                await using(var q=Comando(cn,tx,"""
                    SELECT e.id FROM almacen.equipo_hospitalario e
                    JOIN almacen.articulo a ON a.id=e.articulo_id AND a.activo
                    JOIN almacen.ubicacion u ON u.id=e.ubicacion_id AND u.activo AND u.almacen='CENTRAL'
                    WHERE a.clave=@clave AND e.estado_custodia='ALMACEN' AND e.estado_operativo='DISPONIBLE'
                      AND NOT e.bloqueado_revision
                      AND NOT EXISTS(SELECT FROM almacen.asignacion_equipo x WHERE x.equipo_id=e.id AND x.devuelto_en IS NULL)
                    ORDER BY e.id LIMIT @n FOR UPDATE OF e
                    """,("clave",p.ClaveEquipo),("n",p.Cantidad-partida.Autorizada)))
                { await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct)) ids.Add(r.GetGuid(0)); }
                Exigir(ids.Count==p.Cantidad-partida.Autorizada,"No hay suficientes piezas disponibles para "+p.ClaveEquipo+". Autoriza una cantidad menor.",409);
                foreach(var equipo in ids)
                    await Ejecutar(cn,tx,"""
                        UPDATE almacen.equipo_hospitalario SET estado_custodia='RESERVADO',version=version+1 WHERE id=@e;
                        INSERT INTO almacen.reserva_equipo_domiciliario(equipo_id,solicitud_id) VALUES(@e,@s)
                        """,ct,("e",equipo),("s",s.SolicitudId));
                await Ejecutar(cn,tx,"""
                    UPDATE almacen.solicitud_equipo_partida p SET autorizada=@n FROM almacen.articulo a
                    WHERE p.articulo_id=a.id AND p.solicitud_id=@s AND a.clave=@clave
                    """,ct,("n",p.Cantidad),("s",s.SolicitudId),("clave",p.ClaveEquipo));
            }
            var estado=aprobar?"AUTORIZADO":"RECHAZADO";
            await Ejecutar(cn,tx,"UPDATE almacen.solicitud_equipo SET estado=@estado,motivo=@m WHERE id=@s",ct,("estado",estado),("m",datos.Motivo),("s",s.SolicitudId));
            return estado;
        },ct);
    }

    public Task<SeguimientoEquipo> Entregar(string folio,EntregaEquipo datos,Guid actor,CancellationToken ct)
    {
        Exigir(datos is not null && datos.OperacionId!=Guid.Empty && datos.Equipos is {Count:>0 and <=100}
            && datos.Equipos.All(e=>e!=Guid.Empty) && datos.Equipos.Distinct().Count()==datos.Equipos.Count
            && ReceptorValido(datos.ReceptorReal) && datos.FechaPrevistaDevolucion!=default,"Entrega, receptor o equipos invalidos.");
        return Operar(folio,datos!.OperacionId,"ENTREGA",datos,null,actor,async(cn,tx,s)=>
        {
            Exigir(s.Estado is "AUTORIZADO" or "ENTREGADO_PARCIAL" or "DEVUELTO_PARCIAL","La solicitud no admite entregas.",409);
            Exigir(datos.FechaPrevistaDevolucion>DateTimeOffset.UtcNow,"La fecha prevista de devolucion debe ser futura.");
            foreach(var equipo in datos.Equipos.Order())
            {
                var reserva=await Escalar(cn,tx,"""
                    SELECT e.id FROM almacen.equipo_hospitalario e
                    JOIN almacen.reserva_equipo_domiciliario r ON r.equipo_id=e.id AND r.solicitud_id=@s
                    JOIN almacen.articulo a ON a.id=e.articulo_id AND a.activo
                    JOIN almacen.ubicacion u ON u.id=e.ubicacion_id AND u.activo
                    WHERE e.id=@e AND e.estado_custodia='RESERVADO' AND e.estado_operativo='DISPONIBLE' AND NOT e.bloqueado_revision
                    FOR UPDATE OF e
                    """,ct,("s",s.SolicitudId),("e",equipo));
                Exigir(reserva is Guid,"La pieza no esta reservada y disponible para esta solicitud.",409);
                await Ejecutar(cn,tx,"""
                    INSERT INTO almacen.asignacion_equipo(equipo_id,area_id,entregado_por,solicitud_equipo_id,receptor_domiciliario,fecha_prevista_devolucion)
                    SELECT @e,area_id,@actor,id,@receptor::jsonb,@fecha FROM almacen.solicitud_equipo WHERE id=@s;
                    DELETE FROM almacen.reserva_equipo_domiciliario WHERE equipo_id=@e AND solicitud_id=@s;
                    UPDATE almacen.equipo_hospitalario SET estado_custodia='ASIGNADO',area_id=(SELECT area_id FROM almacen.solicitud_equipo WHERE id=@s),
                        ubicacion_id=NULL,version=version+1 WHERE id=@e
                    """,ct,("e",equipo),("actor",actor),("s",s.SolicitudId),("receptor",Serializar(datos.ReceptorReal)),("fecha",datos.FechaPrevistaDevolucion.ToUniversalTime()));
            }
            return "ENTREGA";
        },ct);
    }

    public Task<SeguimientoEquipo> Devolver(string folio,DevolucionEquipo datos,Guid actor,CancellationToken ct)
    {
        Exigir(datos is not null && datos.OperacionId!=Guid.Empty && datos.Equipos is {Count:>0 and <=100}
            && datos.Equipos.All(p=>p is not null && p.EquipoId!=Guid.Empty && p.UbicacionId!=Guid.Empty
                && p.Condicion is "BUENA" or "DANADA" or "NO_VERIFICADA" && Texto(p.Observacion,500))
            && datos.Equipos.Select(p=>p.EquipoId).Distinct().Count()==datos.Equipos.Count,"Devolucion, ubicaciones o condiciones invalidas.");
        return Operar(folio,datos!.OperacionId,"DEVOLUCION",datos,null,actor,async(cn,tx,s)=>
        {
            foreach(var p in datos.Equipos.OrderBy(p=>p.EquipoId))
            {
                await Escalar(cn,tx,"SELECT id FROM almacen.equipo_hospitalario WHERE id=@e FOR UPDATE",ct,("e",p.EquipoId));
                var asignacion=await Escalar(cn,tx,"SELECT id FROM almacen.asignacion_equipo WHERE equipo_id=@e AND solicitud_equipo_id=@s AND devuelto_en IS NULL FOR UPDATE",ct,("e",p.EquipoId),("s",s.SolicitudId));
                Exigir(asignacion is Guid,"La pieza no tiene un prestamo abierto en esta solicitud.",409);
                await Ejecutar(cn,tx,"""
                    UPDATE almacen.asignacion_equipo SET devuelto_en=now(),recibido_devolucion_por=@actor,
                        condicion_devolucion=@condicion,observacion=@obs WHERE id=@id;
                    UPDATE almacen.equipo_hospitalario SET estado_custodia='ALMACEN',area_id=NULL,ubicacion_id=@u,
                        bloqueado_revision=true,version=version+1 WHERE id=@e
                    """,ct,("actor",actor),("condicion",p.Condicion),("obs",p.Observacion),("id",asignacion!),
                    ("u",p.UbicacionId),("e",p.EquipoId));
            }
            return "DEVOLUCION";
        },ct);
    }

    public Task<SeguimientoEquipo> Cancelar(string folio,CancelacionEquipo datos,Guid? area,Guid actor,CancellationToken ct)
    {
        Exigir(datos is not null && datos.OperacionId!=Guid.Empty && Texto(datos.Motivo,500),"Indica operacion y motivo de cancelacion.");
        return Operar(folio,datos!.OperacionId,"CANCELACION",datos,area,actor,async(cn,tx,s)=>
        {
            Exigir(s.Estado is "SOLICITADO" or "AUTORIZADO" && s.Equipos.Count==0,"Solo se cancela antes de la primera entrega.",409);
            // Mismo orden de bloqueo que autorizacion/entrega.
            await Ejecutar(cn,tx,"""
                SELECT e.id FROM almacen.equipo_hospitalario e JOIN almacen.reserva_equipo_domiciliario r ON r.equipo_id=e.id
                    WHERE r.solicitud_id=@s ORDER BY e.id FOR UPDATE OF e;
                UPDATE almacen.equipo_hospitalario SET estado_custodia='ALMACEN',version=version+1
                    WHERE id IN(SELECT equipo_id FROM almacen.reserva_equipo_domiciliario WHERE solicitud_id=@s);
                DELETE FROM almacen.reserva_equipo_domiciliario WHERE solicitud_id=@s;
                UPDATE almacen.solicitud_equipo SET estado='CANCELADO',motivo=@m WHERE id=@s
                """,ct,("s",s.SolicitudId),("m",datos.Motivo));
            return "CANCELADO";
        },ct);
    }

    private async Task<SeguimientoEquipo> Operar<T>(string folio,Guid operacion,string tipo,T datos,Guid? area,Guid actor,
        Func<NpgsqlConnection,NpgsqlTransaction,SeguimientoEquipo,Task<string>> aplicar,CancellationToken ct)
    {
        await using var cn=await principal.OpenConnectionAsync(ct);
        await using var tx=await cn.BeginTransactionAsync(ct);
        try
        {
            // Serializa una clave de reintento aun cuando se reuse entre solicitudes distintas.
            await Ejecutar(cn,tx,"SELECT pg_advisory_xact_lock(hashtextextended(@k,0))",ct,("k",operacion.ToString()));
            var id=await Escalar(cn,tx,"SELECT id FROM almacen.solicitud_equipo WHERE folio=@f AND (@area::uuid IS NULL OR area_id=@area) FOR UPDATE",ct,("f",folio),("area",area));
            Exigir(id is Guid,"Solicitud no encontrada.",404);
            var contenido=Serializar(datos);
            SeguimientoEquipo? repetido=null;
            await using(var q=Comando(cn,tx,"SELECT resultado,solicitud_id=@s AND tipo=@tipo AND datos=@datos::jsonb FROM almacen.operacion_prestamo_equipo WHERE operacion_id=@op",
                ("s",id!),("tipo",tipo),("datos",contenido),("op",operacion)))
            {
                await using var r=await q.ExecuteReaderAsync(ct);
                if(await r.ReadAsync(ct))
                { Exigir(r.GetBoolean(1),"Operacion ya utilizada con otros datos.",409);repetido=JsonSerializer.Deserialize<SeguimientoEquipo>(r.GetString(0),Json)!; }
            }
            if(repetido is not null) { await tx.CommitAsync(ct);return repetido; }
            var s=(await Leer(cn,tx,folio,area,ct))!;
            var accion=await aplicar(cn,tx,s);
            await Auditar(cn,tx,s.SolicitudId,actor,accion,ct);
            var resultado=(await Leer(cn,tx,folio,area,ct))!;
            await Ejecutar(cn,tx,"INSERT INTO almacen.operacion_prestamo_equipo(operacion_id,solicitud_id,tipo,datos,resultado) VALUES(@op,@s,@tipo,@datos::jsonb,@r::jsonb)",ct,
                ("op",operacion),("s",s.SolicitudId),("tipo",tipo),("datos",contenido),("r",Serializar(resultado)));
            await tx.CommitAsync(ct);return resultado;
        }
        catch(PostgresException ex) when(ex.SqlState is "P0001" or "23505" or "23503" or "23514")
        { throw new PrestamoEquipoException("La operacion entra en conflicto con la disponibilidad, ubicacion o asignacion del equipo."); }
    }

    private static async Task<SeguimientoEquipo?> Leer(NpgsqlConnection cn,NpgsqlTransaction tx,string folio,Guid? area,CancellationToken ct)
    {
        Guid id,paciente;string referencia,estado;string? motivo;DateTimeOffset fecha;ReceptorEquipo? receptor;
        await using(var q=Comando(cn,tx,"SELECT id,folio_referencia,paciente_uuid,estado,motivo,fecha_requerida,datos_originales->'receptorPrevisto' FROM almacen.solicitud_equipo WHERE folio=@f AND (@area::uuid IS NULL OR area_id=@area)",("f",folio),("area",area)))
        {
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            id=r.GetGuid(0);referencia=r.GetString(1);paciente=r.GetGuid(2);estado=r.GetString(3);motivo=r.IsDBNull(4)?null:r.GetString(4);fecha=r.GetFieldValue<DateTimeOffset>(5);
            receptor=r.IsDBNull(6)?null:JsonSerializer.Deserialize<ReceptorEquipo>(r.GetString(6),Json);
        }
        var partidas=new List<SeguimientoPartidaEquipo>();
        await using(var q=Comando(cn,tx,"""
            SELECT a.clave,p.solicitada,p.autorizada,count(x.id)::integer,count(x.id) FILTER(WHERE x.devuelto_en IS NOT NULL)::integer,a.nombre
            FROM almacen.solicitud_equipo_partida p JOIN almacen.articulo a ON a.id=p.articulo_id
            LEFT JOIN almacen.equipo_hospitalario e ON e.articulo_id=a.id
            LEFT JOIN almacen.asignacion_equipo x ON x.equipo_id=e.id AND x.solicitud_equipo_id=p.solicitud_id
            WHERE p.solicitud_id=@s GROUP BY a.clave,a.nombre,p.solicitada,p.autorizada ORDER BY a.clave
            """,("s",id)))
        {
            await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))
                partidas.Add(new(r.GetString(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(1)-r.GetInt32(3),r.GetInt32(4)){Nombre=r.GetString(5)});
        }
        var equipos=new List<PiezaPrestada>();
        await using(var q=Comando(cn,tx,"""
            SELECT e.id,e.numero_inventario,a.clave,x.entregado_en,x.fecha_prevista_devolucion,x.devuelto_en,x.condicion_devolucion,x.receptor_domiciliario
            FROM almacen.asignacion_equipo x JOIN almacen.equipo_hospitalario e ON e.id=x.equipo_id
            JOIN almacen.articulo a ON a.id=e.articulo_id WHERE x.solicitud_equipo_id=@s ORDER BY x.entregado_en,e.id
            """,("s",id)))
        {
            await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))
                equipos.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.IsDBNull(3)?null:r.GetFieldValue<DateTimeOffset>(3),r.GetFieldValue<DateTimeOffset>(4),
                    r.IsDBNull(5)?null:r.GetFieldValue<DateTimeOffset>(5),r.IsDBNull(6)?null:r.GetString(6))
                    {ReceptorReal=r.IsDBNull(7)?null:JsonSerializer.Deserialize<ReceptorEquipo>(r.GetString(7),Json)});
        }
        if(estado=="AUTORIZADO")
        {
            var entregadas=partidas.Sum(p=>p.Entregada);var devueltas=partidas.Sum(p=>p.Devuelta);
            var pendientes=partidas.Sum(p=>p.Pendiente);
            if(entregadas>0)
                estado=devueltas==entregadas && pendientes==0?"DEVUELTO":devueltas>0?"DEVUELTO_PARCIAL":pendientes>0?"ENTREGADO_PARCIAL":"ENTREGADO";
        }
        var reservas=new List<ReservaPiezaEquipo>();
        await using(var q=Comando(cn,tx,"""
            SELECT e.id,e.numero_inventario,a.clave FROM almacen.reserva_equipo_domiciliario r
            JOIN almacen.equipo_hospitalario e ON e.id=r.equipo_id JOIN almacen.articulo a ON a.id=e.articulo_id
            WHERE r.solicitud_id=@s ORDER BY e.id
            """,("s",id)))
        {
            await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))
                reservas.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2)));
        }
        return new(id,folio,referencia,paciente,estado,motivo,fecha,partidas,equipos,reservas){ReceptorPrevisto=receptor};
    }

    private static NpgsqlCommand Comando(NpgsqlConnection cn,NpgsqlTransaction tx,string sql,params (string,object?)[] args)
    {
        var q=new NpgsqlCommand(sql,cn,tx);
        foreach(var (nombre,valor) in args)
        {
            if(valor is null)q.Parameters.AddWithValue(nombre,NpgsqlDbType.Uuid,DBNull.Value);
            else q.Parameters.AddWithValue(nombre,valor);
        }
        return q;
    }
    private static async Task Ejecutar(NpgsqlConnection cn,NpgsqlTransaction tx,string sql,CancellationToken ct,params (string,object?)[] args)
    { await using var q=Comando(cn,tx,sql,args);await q.ExecuteNonQueryAsync(ct); }
    private static async Task<object?> Escalar(NpgsqlConnection cn,NpgsqlTransaction tx,string sql,CancellationToken ct,params (string,object?)[] args)
    { await using var q=Comando(cn,tx,sql,args);return await q.ExecuteScalarAsync(ct); }
    private static Task Auditar(NpgsqlConnection cn,NpgsqlTransaction tx,Guid id,Guid actor,string accion,CancellationToken ct)
        => Ejecutar(cn,tx,"SELECT almacen.auditar_prestamo_equipo(@actor,@id,@accion)",ct,("actor",actor),("id",id),("accion",accion));
}
