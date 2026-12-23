#!/usr/bin/env bash
# Replaces the database with a backup: ./restore.sh backups/<file>.dump
# The backup first goes to a second database. Until that one is complete, nothing stops and nothing is lost.
set -euo pipefail
file=${1:?Name the file, such as backups/clinic-20260501T030000Z.dump}
[ -f "$file" ] || { echo "There is no file $file" >&2; exit 1; }
file=$(realpath "$file")
cd "$(dirname "$0")"
sql() { docker compose exec -T database psql -q -v ON_ERROR_STOP=1 -U clinic_owner -d postgres -c "$1"; }

docker compose up -d --wait database
sql "DROP DATABASE IF EXISTS clinic_restored"
sql "CREATE DATABASE clinic_restored"
docker compose exec -T database pg_restore -U clinic_owner -d clinic_restored --single-transaction --exit-on-error <"$file"

docker compose stop api cleanup backup
sql "DROP DATABASE IF EXISTS clinic WITH (FORCE)"
sql "ALTER DATABASE clinic_restored RENAME TO clinic"
# The migrations bring an older backup to this version. The cleanup removes what expired in the meantime.
docker compose up -d --wait
echo "Restored $file"
