BEGIN;
DO $$
DECLARE a uuid:=gen_random_uuid(); l uuid:=gen_random_uuid(); u uuid:=gen_random_uuid(); v uuid:=gen_random_uuid();
    e uuid:=gen_random_uuid(); op uuid:=gen_random_uuid(); usuario uuid:=gen_random_uuid();
BEGIN
    INSERT INTO almacen.articulo(id,clave,nombre,categoria_id,unidad_medida,controla_lote)
      SELECT a,left(a::text,20),'Prueba CU-08',id,'PZA',true FROM almacen.categoria WHERE clave='CURACION';
    INSERT INTO almacen.lote(id,articulo_id,lote) VALUES(l,a,'L1');
    INSERT INTO almacen.ubicacion(id,clave,almacen) VALUES(u,left(u::text,20),'CENTRAL'),(v,left(v::text,20),'CENTRAL');
    INSERT INTO almacen.existencia(id,articulo_id,lote_id,ubicacion_id,cantidad) VALUES(e,a,l,u,100);
    INSERT INTO almacen.cuarentena(existencia_id,cantidad,motivo,registrado_por) VALUES(e,20,'Revision',usuario);
    BEGIN
        PERFORM almacen.reubicar(op,e,v,81,usuario);
        RAISE EXCEPTION 'Acepto saldo bloqueado' USING ERRCODE='XX000';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    PERFORM almacen.reubicar(op,e,v,30,usuario);
    PERFORM almacen.reubicar(op,e,v,30,usuario);
    IF (SELECT cantidad FROM almacen.existencia WHERE id=e) IS DISTINCT FROM 70
       OR (SELECT cantidad FROM almacen.existencia WHERE ubicacion_id=v AND lote_id=l) IS DISTINCT FROM 30
       OR (SELECT count(*) FROM almacen.movimiento WHERE referencia_id=op AND lote_id=l)<>2 THEN
        RAISE EXCEPTION 'Saldos, lote o movimientos incorrectos';
    END IF;
END $$;
ROLLBACK;
