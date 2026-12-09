#!/usr/bin/env bash
set -eu

if [ "$(id -u)" -eq 0 ]; then
    chown postgres:postgres "$(dirname "$PGDATA")"
    exec gosu postgres bash "$0"
fi

umask 077
passfile="$(dirname "$PGDATA")/replicacion.pgpass"
escaped_password="$(printf '%s' "$ALMACEN_REPLICA_PASSWORD" | sed 's/[\\:]/\\&/g')"
printf 'principal:5432:replication:replicador:%s\n' "$escaped_password" > "$passfile"
chmod 0600 "$passfile"
unset escaped_password ALMACEN_REPLICA_PASSWORD

if [ ! -s "$PGDATA/PG_VERSION" ]; then
    temporal="$(mktemp -d "$(dirname "$PGDATA")/copia.XXXXXX")"
    trap 'rm -rf -- "$temporal"' EXIT
    pg_basebackup --dbname="host=principal port=5432 user=replicador passfile=$passfile" \
        --pgdata="$temporal" --wal-method=stream --write-recovery-conf --no-password
    mv -T -- "$temporal" "$PGDATA"
    trap - EXIT
fi

exec postgres -D "$PGDATA" -c hot_standby=on
