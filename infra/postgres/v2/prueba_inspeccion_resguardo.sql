BEGIN;
DO $$
DECLARE z uuid:=gen_random_uuid(); a uuid:=gen_random_uuid(); l uuid:=gen_random_uuid();
        actor uuid:=gen_random_uuid(); r uuid;
BEGIN
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(z,left(z::text,20),'CENTRAL');
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
        SELECT a,left(a::text,20),'Prueba CU-09',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(l,a,'L1');
    INSERT INTO almacen.existencia(articulo_id,lote_id,ubicacion_id,cantidad) VALUES(a,l,z,10);
    INSERT INTO almacen.programa_resguardo VALUES(z,60,2,8,30,65,true,true,'responsable-demo');
    r:=almacen.inspeccionar_resguardo(z,actor,8,65,true,true,true,null,null);
    IF EXISTS(SELECT FROM almacen.incidencia_resguardo WHERE inspeccion_id=r) THEN RAISE EXCEPTION 'Incidencia inesperada'; END IF;
    r:=almacen.inspeccionar_resguardo(z,actor,9,50,true,true,true,'observada','referencia-demo');
    IF NOT EXISTS(SELECT FROM almacen.incidencia_resguardo i JOIN almacen.condicion_resguardo c ON c.id=i.inspeccion_id
        WHERE c.id=r AND c.ubicacion_id=z AND c.usuario_id=actor AND hasta-desde=interval '60 minutes'
          AND destinatario='responsable-demo' AND motivos=ARRAY['TEMPERATURA_FUERA_DE_RANGO']
          AND productos @> jsonb_build_array(jsonb_build_object('articuloId',a,'loteId',l,'cantidad',10))) THEN
        RAISE EXCEPTION 'Faltan datos de la incidencia';
    END IF;
    r:=almacen.inspeccionar_resguardo(z,actor,null,null,false,null,false,null,null);
    IF NOT EXISTS(SELECT FROM almacen.incidencia_resguardo WHERE inspeccion_id=r AND cardinality(motivos)=5) THEN
        RAISE EXCEPTION 'No detecto lectura ausente o verificaciones pendientes';
    END IF;
END $$;
ROLLBACK;
