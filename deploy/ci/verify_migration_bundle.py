#!/usr/bin/env python3
"""Verify an isolated CI SQL bundle against the exact checked-out revision."""

import hashlib
import re
import sys
from pathlib import Path

from verify_migration_manifest import validate


def verify(bundle: Path, source: Path, source_sha: str) -> None:
    if not re.fullmatch(r"[0-9a-f]{40}", source_sha):
        raise ValueError("La revisión debe ser un SHA completo")
    migrations = validate(source)
    expected = {"manifest.json", "source-sha.txt", *(m["file"] for m in migrations)}
    entries = list(bundle.iterdir())
    if any(p.is_symlink() or not p.is_file() for p in entries):
        raise ValueError("El paquete contiene entradas no válidas")
    if {p.name for p in entries} != expected | {"SHA256SUMS"}:
        raise ValueError("El paquete contiene archivos faltantes o adicionales")
    if (bundle / "source-sha.txt").read_text(encoding="utf-8").strip() != source_sha:
        raise ValueError("La revisión del paquete no coincide")
    checksums = {}
    for line in (bundle / "SHA256SUMS").read_text(encoding="utf-8").splitlines():
        match = re.fullmatch(r"([0-9a-f]{64})  \./([^/]+)", line)
        if not match or match[2] in checksums:
            raise ValueError("Lista de huellas inválida")
        checksums[match[2]] = match[1]
    if set(checksums) != expected:
        raise ValueError("La lista de huellas está incompleta")
    for name in expected:
        content = (bundle / name).read_bytes()
        if hashlib.sha256(content).hexdigest() != checksums[name]:
            raise ValueError("La huella de un archivo no coincide")
        if name != "source-sha.txt" and content != (source / name).read_bytes():
            raise ValueError("El SQL o manifiesto no coincide con la revisión")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Uso: verify_migration_bundle.py PAQUETE SHA")
    try:
        verify(Path(sys.argv[1]), Path("deploy/sql/incrementales"), sys.argv[2])
    except (ValueError, OSError) as error:
        raise SystemExit(f"Paquete incremental inválido: {error}")
    print("Paquete incremental y revisión verificados. No se aplicó SQL.")
