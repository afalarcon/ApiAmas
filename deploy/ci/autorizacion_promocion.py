#!/usr/bin/env python3
"""Comprueba un permiso local confiable; no crea permisos ni despliega."""
import datetime as dt
import json
import os
from pathlib import Path
import re
import stat


class InvalidGrant(ValueError):
    pass


FIELDS = {'schema', 'service', 'source_sha', 'image_id', 'archive_sha256', 'run_id',
          'run_attempt', 'baseline_sha256', 'backup_reference_sha256', 'backup_verified_at',
          'approved_at', 'expires_at'}


def unique_pairs(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise InvalidGrant('Campo duplicado')
        result[key] = value
    return result


def timestamp(value):
    try:
        return dt.datetime.strptime(value, '%Y-%m-%dT%H:%M:%SZ').replace(tzinfo=dt.timezone.utc)
    except (ValueError, TypeError):
        raise InvalidGrant('Fecha inválida') from None


def read_trusted(path, *, trusted_root, owner_uid=0):
    """Lee solo un archivo privado bajo un directorio previamente confiable.

    El instalador debe fijar trusted_root y owner_uid; nunca aceptar esos valores
    de una solicitud SSH. La propiedad del directorio padre de trusted_root debe
    protegerse por separado durante la instalación.
    """
    path, root = Path(path), Path(trusted_root)
    if not path.is_absolute() or not root.is_absolute() or path == root:
        raise InvalidGrant('Ruta inválida')
    try:
        relative = path.relative_to(root)
    except ValueError:
        raise InvalidGrant('Ruta fuera del directorio confiable') from None
    if '..' in relative.parts or len(relative.parts) != 1:
        raise InvalidGrant('Ruta de permiso inválida')
    try:
        directory = root.lstat()
        if not stat.S_ISDIR(directory.st_mode) or directory.st_uid != owner_uid or directory.st_mode & 0o022:
            raise InvalidGrant('Directorio no confiable')
        fd = os.open(str(path), os.O_RDONLY | os.O_NOFOLLOW | getattr(os, 'O_CLOEXEC', 0))
        with os.fdopen(fd, 'rb') as stream:
            info = os.fstat(stream.fileno())
            if (not stat.S_ISREG(info.st_mode) or info.st_uid != owner_uid or
                    stat.S_IMODE(info.st_mode) != 0o600 or info.st_nlink != 1 or info.st_size > 16384):
                raise InvalidGrant('Permiso local no confiable')
            raw = stream.read(16385)
            if len(raw) > 16384:
                raise InvalidGrant('Permiso local demasiado grande')
        return json.loads(raw, object_pairs_hook=unique_pairs)
    except (OSError, UnicodeError, json.JSONDecodeError):
        raise InvalidGrant('No se pudo leer el permiso') from None


def validate_grant(grant, candidate, *, expected_run, expected_attempt, baseline_sha256, now,
                   max_approval_window, max_backup_age):
    """Comprueba alcance y vigencia; no autentica CI ni comprueba el respaldo."""
    if not isinstance(grant, dict) or set(grant) != FIELDS or type(grant['schema']) is not int or grant['schema'] != 1:
        raise InvalidGrant('Formato de permiso inválido')
    if now.tzinfo is None or now.utcoffset() != dt.timedelta(0):
        raise InvalidGrant('Reloj no está en UTC')
    if (not isinstance(max_approval_window, dt.timedelta) or max_approval_window <= dt.timedelta(0) or
            not isinstance(max_backup_age, dt.timedelta) or max_backup_age <= dt.timedelta(0)):
        raise InvalidGrant('Política de vigencia inválida')
    if (grant['service'] != candidate.service or grant['source_sha'] != candidate.source_sha or
            grant['image_id'] != candidate.image_id or grant['archive_sha256'] != candidate.archive_sha256):
        raise InvalidGrant('El permiso no corresponde a la candidata')
    if (type(grant['run_id']) is not int or grant['run_id'] < 1 or grant['run_id'] != expected_run or
            type(grant['run_attempt']) is not int or grant['run_attempt'] < 1 or grant['run_attempt'] != expected_attempt):
        raise InvalidGrant('La ejecución no coincide')
    for field in ('baseline_sha256', 'backup_reference_sha256'):
        if not isinstance(grant[field], str) or not re.fullmatch(r'[0-9a-f]{64}', grant[field]):
            raise InvalidGrant('Huella inválida')
    if grant['baseline_sha256'] != baseline_sha256:
        raise InvalidGrant('La línea base no coincide')
    approved = timestamp(grant['approved_at'])
    expires = timestamp(grant['expires_at'])
    backup = timestamp(grant['backup_verified_at'])
    if not (backup <= approved <= now < expires and expires - approved <= max_approval_window
            and now - backup <= max_backup_age):
        raise InvalidGrant('Permiso o evidencia de respaldo fuera de vigencia')
    return True
