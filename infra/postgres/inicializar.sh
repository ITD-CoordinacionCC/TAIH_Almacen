#!/usr/bin/env bash
set -eu
psql -v ON_ERROR_STOP=1 --username postgres --dbname hsp_almacen \
  --set=lector="$LECTOR_PASSWORD" --set=replica="$REPLICA_PASSWORD" <<'SQL'
CREATE ROLE almacen_lector LOGIN PASSWORD :'lector';
GRANT USAGE ON SCHEMA almacen TO almacen_lector;
GRANT SELECT ON almacen.v_existencia_disponible, almacen.articulo, almacen.lote, almacen.ubicacion TO almacen_lector;
GRANT SELECT ON almacen.entrega_prevista, almacen.entrega_prevista_detalle TO almacen_lector;
CREATE ROLE replicador LOGIN REPLICATION PASSWORD :'replica';
SQL
printf '\nhost replication replicador samenet scram-sha-256\n' >> "$PGDATA/pg_hba.conf"
