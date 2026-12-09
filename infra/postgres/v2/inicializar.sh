#!/usr/bin/env bash
(
    set -eu

    psql -X -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
        --file /opt/almacen/esquema.sql --file /opt/almacen/roles.sql

    printf '\nhost replication replicador samenet scram-sha-256\n' >> "$PGDATA/pg_hba.conf"
)
