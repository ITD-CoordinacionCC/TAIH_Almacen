#!/usr/bin/env bash
set -eu
export PGPASSWORD="$REPLICA_PASSWORD"
if [ ! -s "$PGDATA/PG_VERSION" ]; then
    temporal=$(mktemp -d "$(dirname "$PGDATA")/copia.XXXXXX")
    trap 'rm -rf -- "$temporal"' EXIT
    pg_basebackup -h principal -U replicador -D "$temporal" --checkpoint=fast -X stream -R -w
    mv "$temporal" "$PGDATA"
    trap - EXIT
fi
exec postgres -D "$PGDATA"
