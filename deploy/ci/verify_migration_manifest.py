#!/usr/bin/env python3
"""Validate the reviewed forward-only migration inventory; never connect to production."""

import hashlib
import json
import re
import sys
from pathlib import Path

BASELINE = "20261228020037_AddOrderAssignee"
MIGRATION_ID = re.compile(r"^[0-9]{14}_[A-Za-z][A-Za-z0-9_]*$")
SHA256 = re.compile(r"^[0-9a-f]{64}$")


def validate(directory: Path) -> list[dict[str, str]]:
    directory = directory.resolve(strict=True)
    manifest_path = directory / "manifest.json"
    if manifest_path.is_symlink():
        raise ValueError("El manifiesto no puede ser un enlace simbólico")
    data = json.loads(manifest_path.read_text(encoding="utf-8"))
    if not isinstance(data, dict) or set(data) != {"version", "baseline", "migrations"}:
        raise ValueError("El manifiesto tiene campos inválidos")
    if type(data["version"]) is not int or data["version"] != 1 or data["baseline"] != BASELINE:
        raise ValueError("Versión o migración de partida inesperada")
    if not isinstance(data["migrations"], list):
        raise ValueError("La lista de migraciones es inválida")

    previous, files = BASELINE, set()
    for migration in data["migrations"]:
        if not isinstance(migration, dict) or set(migration) != {"id", "file", "sha256"}:
            raise ValueError("Entrada de migración inválida")
        identifier, filename, digest = migration["id"], migration["file"], migration["sha256"]
        if not all(isinstance(x, str) for x in (identifier, filename, digest)):
            raise ValueError("La migración debe usar campos de texto")
        if not MIGRATION_ID.fullmatch(identifier) or identifier <= previous:
            raise ValueError("Los identificadores deben ser posteriores y estar ordenados")
        if filename != identifier + ".sql" or filename in files or not SHA256.fullmatch(digest):
            raise ValueError("Nombre, repetición o huella de migración inválidos")
        path = directory / filename
        if path.is_symlink() or not path.is_file() or path.resolve().parent != directory:
            raise ValueError("La migración debe ser un archivo regular en el directorio")
        if hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            raise ValueError("La huella del SQL no coincide con el manifiesto")
        previous = identifier
        files.add(filename)

    found = {p.name for p in directory.glob("*.sql")}
    if found != files:
        raise ValueError("Todos los SQL incrementales deben estar registrados")
    return data["migrations"]


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Uso: verify_migration_manifest.py DIRECTORIO")
    try:
        migrations = validate(Path(sys.argv[1]))
    except (OSError, ValueError, json.JSONDecodeError) as error:
        raise SystemExit(f"Inventario incremental inválido: {error}")
    print(f"Inventario incremental válido: {len(migrations)} archivo(s). La revisión SQL sigue siendo obligatoria.")
