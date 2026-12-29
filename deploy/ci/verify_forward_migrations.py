#!/usr/bin/env python3
"""Exercise registered SQL on the disposable PostgreSQL service created by CI."""

import os
import re
import subprocess
import sys
from pathlib import Path

from verify_migration_manifest import BASELINE, validate

DIRECTORY = Path("deploy/sql/incrementales")


def main() -> None:
    migrations = validate(DIRECTORY)
    if os.environ.get("GITHUB_ACTIONS") != "true":
        raise ValueError("Solo se permite ejecutar en el servicio efímero de CI")
    container = os.environ.get("CI_PG_CONTAINER", "")
    if not re.fullmatch(r"[a-f0-9]{12,64}", container):
        raise ValueError("Identificador de contenedor de prueba inválido")
    command = ["docker", "exec", "-i", container, "psql", "-X", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "amas_ci_test"]

    def query(sql: str) -> str:
        result = subprocess.run(command, input=sql, text=True, capture_output=True, check=True, timeout=60)
        return result.stdout.strip()

    if query("SELECT current_database();") != "amas_ci_test":
        raise ValueError("La base no es la base efímera esperada")
    before = query('SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";').splitlines()
    if len(before) != 16 or before[-1] != BASELINE:
        raise ValueError("La base de CI no tiene el historial de partida esperado")

    for migration in migrations:
        sql = (DIRECTORY / migration["file"]).read_text(encoding="utf-8")
        query(sql)
        expected = before + [migration["id"]]
        after = query('SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";').splitlines()
        if after != expected:
            raise ValueError("La migración no registró exactamente el identificador esperado")
        preserved = query('''SELECT EXISTS (SELECT 1 FROM core.customers
          WHERE "Id"='f0000000-0000-4000-8000-000000000001' AND "FullName"='CI cliente ficticio')
          AND EXISTS (SELECT 1 FROM core.orders
          WHERE "Id"='f0000000-0000-4000-8000-000000000002'
          AND "CustomerId"='f0000000-0000-4000-8000-000000000001' AND "Status"='Pending' AND "Total"=123);''')
        if preserved != "t":
            raise ValueError("La migración alteró datos ficticios preexistentes")
        before = after
    print(f"Ensayo incremental aislado completado: {len(migrations)} archivo(s).")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        print(f"Falló el ensayo incremental: {error}", file=sys.stderr)
        raise SystemExit(1)
