#!/usr/bin/env bash
# CI-only: the given container must be the fresh postgres service of this job.
set -euo pipefail
[[ "${GITHUB_ACTIONS:-}" == 'true' ]] || { echo 'Run only in the isolated CI environment.' >&2; exit 1; }
container=${CI_PG_CONTAINER:?Missing isolated postgres service ID}
[[ "$container" =~ ^[a-f0-9]{12,64}$ ]] || { echo 'Invalid container ID.' >&2; exit 1; }
candidate=deploy/sql/candidatos/20261228-incremental-copia-12.sql
expected_sha=4ec4aae9c85e7a7b5b469d9a70500b391ba6762dfe35ab3b66fc383a2eaad401
actual_sha=$(sha256sum "$candidate" | cut -d ' ' -f 1)
[[ "$actual_sha" == "$expected_sha" ]] || { echo 'Previously released SQL has changed; add a new reviewed migration instead.' >&2; exit 1; }
pg() { docker exec -i "$container" psql -X -qAt -U postgres -d amas_ci_test -v ON_ERROR_STOP=1 "$@"; }
[[ "$(pg -c 'SELECT current_database()')" == 'amas_ci_test' ]] || exit 1
[[ "$(pg -c 'SELECT count(*) FROM public."__EFMigrationsHistory"')" == '12' ]] || { echo 'Unexpected CI baseline.' >&2; exit 1; }
if grep -Eiq '^[[:space:]]*(DROP|TRUNCATE|DELETE|UPDATE)[[:space:]]' "$candidate"; then
  echo 'Unexpected destructive or updating statement in candidate.' >&2; exit 1
fi
# Synthetic sentinel data in the job's disposable service only.
pg <<'SQL'
INSERT INTO core.customers ("Id", "FullName", "CreatedAt")
VALUES ('f0000000-0000-4000-8000-000000000001', 'CI cliente ficticio', '2026-01-01 00:00:00+00');
INSERT INTO core.orders ("Id", "CustomerId", "Status", "Total", "CreatedAt")
VALUES ('f0000000-0000-4000-8000-000000000002', 'f0000000-0000-4000-8000-000000000001', 'Pending', 123, '2026-01-01 00:00:00+00');
SQL
pg < "$candidate"
pg < "$candidate"
pg <<'SQL'
DO $$ BEGIN
 IF (SELECT count(*) FROM public."__EFMigrationsHistory") <> 16 THEN
   RAISE EXCEPTION 'History does not contain the expected 16 migrations';
 END IF;
 IF NOT EXISTS (SELECT 1 FROM core.customers WHERE "Id"='f0000000-0000-4000-8000-000000000001' AND "FullName"='CI cliente ficticio') THEN
   RAISE EXCEPTION 'Existing customer was not preserved';
 END IF;
 IF NOT EXISTS (SELECT 1 FROM core.orders WHERE "Id"='f0000000-0000-4000-8000-000000000002' AND "CustomerId"='f0000000-0000-4000-8000-000000000001' AND "Status"='Pending' AND "Total"=123 AND "Source" IS NULL AND "AssignedUserId" IS NULL) THEN
   RAISE EXCEPTION 'Existing order was not preserved';
 END IF;
 IF EXISTS (SELECT 1 FROM core.combination_options) OR EXISTS (SELECT 1 FROM core.combination_option_images) THEN
   RAISE EXCEPTION 'Combination options must not be seeded';
 END IF;
END $$;
SQL
echo 'PASS: incremental candidate, replay and pre-existing sentinel data.'
