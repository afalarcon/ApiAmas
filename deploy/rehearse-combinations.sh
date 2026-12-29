#!/usr/bin/env bash
# Run only against an isolated, disposable PostgreSQL instance.
set -euo pipefail
umask 077
cd "$(dirname "$0")/.."
archive=${1:?Pass an absolute path to the private reference dump}
expected=${2:?Pass the recorded SHA-256}
sql=deploy/sql/20261027-combination-options.sql
gallery=deploy/sql/20261222-combination-images.sql
migration=20261222231732_CombinationOptionImages
[[ "$archive" = /* && -f "$archive" && ! -L "$archive" ]]
[[ "$(shasum -a 256 "$archive" | cut -d' ' -f1)" = "$expected" ]]
[[ "$(docker context inspect desktop-linux --format '{{.Endpoints.docker.Host}}')" = "unix://$HOME/.docker/run/docker.sock" ]]
local_docker() { docker --context desktop-linux "$@"; }
scratch=$(mktemp -d)
cid=
cleanup() {
  if [[ -n "$cid" ]]; then local_docker stop -t 5 "$cid" >/dev/null; fi
  rm -f "$scratch"/{before,after,again,expected,actual,errors}
  rmdir "$scratch"
}
trap cleanup EXIT
cid=$(local_docker run -d --rm --pull never --network none --log-driver none \
  --tmpfs /var/lib/postgresql/data:rw,size=1g --tmpfs /run:rw \
  -e POSTGRES_HOST_AUTH_METHOD=reject -e POSTGRES_INITDB_ARGS=--auth-host=reject \
  --entrypoint sh postgres:17 -ec 'export POSTGRES_PASSWORD="$(head -c 32 /dev/urandom | base64)"; exec docker-entrypoint.sh postgres -c listen_addresses=')
run_pg() { local_docker exec -i "$cid" "$@"; }
for i in {1..40}; do
  if run_pg sh -c 'test "$(cat /proc/1/comm)" = postgres && pg_isready -q -U postgres'; then break; fi
  sleep 1
done
run_pg createdb -U postgres rehearsal
run_pg pg_restore -U postgres -d rehearsal -w -e -1 -O -x < "$archive" 2>"$scratch/errors" || { echo "Restore failed"; exit 1; }
query() { run_pg psql -XqAt -v ON_ERROR_STOP=1 -U postgres -d rehearsal "$@"; }
history() { query -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY 1'; }
for file in Amas.Infrastructure/Persistence/Migrations/[0-9]*.cs; do
  [[ "$file" == *.Designer.cs ]] || basename "$file" .cs
done | LC_ALL=C sort > "$scratch/expected"
history > "$scratch/actual"
[[ "$(tail -1 "$scratch/expected")" = "$migration" ]]
if [[ -z "$(query -c "SELECT to_regclass('core.combination_options')")" ]]; then
  sed '$d' "$scratch/expected" | sed '$d' | cmp - "$scratch/actual"
  query < "$sql" >/dev/null
fi
sed '$d' "$scratch/expected" | cmp - <(history)
[[ -z "$(query -c "SELECT to_regclass('core.combination_option_images')")" ]]
fingerprint() {
  query <<'SQL'
SELECT format('SELECT %L, count(*), encode(sha256(convert_to(coalesce(string_agg(h, '''' ORDER BY h), ''''), ''UTF8'')), ''hex'') FROM (SELECT encode(sha256(convert_to(to_jsonb(t)::text, ''UTF8'')), ''hex'') h FROM %I.%I t) s',schemaname||'.'||tablename,schemaname,tablename)
FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema')
AND (schemaname,tablename) NOT IN (('public','__EFMigrationsHistory'),('core','combination_option_images'))
ORDER BY schemaname,tablename
\gexec
SELECT schemaname,sequencename,last_value FROM pg_sequences ORDER BY 1,2;
SQL
}
fingerprint > "$scratch/before"
for phase in after again; do
  query < "$sql" > /dev/null
  query < "$gallery" > /dev/null
  history | cmp - "$scratch/expected"
  fingerprint > "$scratch/$phase"
  cmp "$scratch/before" "$scratch/$phase"
  [[ "$(query -c "SELECT count(*) FROM core.combination_options o LEFT JOIN core.combination_option_images i ON i.\"OptionId\"=o.\"Id\" AND i.\"Position\"=0 WHERE o.\"Kind\"='product' AND o.\"ImageUrl\" IS DISTINCT FROM i.\"Url\"")" = 0 ]]
  [[ "$(query -c "SELECT count(*) FROM pg_indexes WHERE schemaname='core' AND tablename='combination_options'")" = 3 ]]
  [[ "$(query -c "SELECT count(*) FROM pg_constraint WHERE conrelid='core.combination_options'::regclass AND convalidated")" = 5 ]]
done
query -c "SELECT count(*) AS tables_checked FROM pg_tables WHERE schemaname IN ('core','identity','automation') AND tablename <> 'combination_option_images'"
echo 'PASS: restore, migration, replay, data and sequences'
shasum -a 256 "$sql" "$gallery"
