#!/usr/bin/env python3
"""Copia e inspecciona una candidata en custodia privada; no la carga ni activa."""
import hashlib
import os
from pathlib import Path
import stat
import tempfile

from motor_promocion import PromotionError
from verificar_archivo_docker import verify


MAX_ARCHIVE = 512 * 1024 * 1024


def stage(candidate, incoming, private_dir, *, incoming_owner, private_owner=0):
    """Custodia bytes fijados por una autorización externa aún no implementada.

    Los directorios y propietarios deben fijarse por configuración confiable,
    nunca por una solicitud SSH. Los padres de private_dir también deben estar
    protegidos. No prueba la procedencia, respaldo ni autoriza el despliegue.
    """
    candidate.validate()
    incoming, private_dir = Path(incoming), Path(private_dir)
    if not incoming.is_absolute() or not private_dir.is_absolute():
        raise PromotionError('Rutas de custodia inválidas')
    try:
        private = private_dir.lstat()
        if (not stat.S_ISDIR(private.st_mode) or private.st_uid != private_owner or
                stat.S_IMODE(private.st_mode) != 0o700):
            raise PromotionError('Directorio privado no confiable')
        source_fd = os.open(str(incoming), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK | getattr(os, 'O_CLOEXEC', 0))
        temp_name = None
        try:
            with os.fdopen(source_fd, 'rb') as source:
                info = os.fstat(source.fileno())
                if (not stat.S_ISREG(info.st_mode) or info.st_uid != incoming_owner or
                        stat.S_IMODE(info.st_mode) != 0o600 or info.st_nlink != 1 or
                        info.st_size < 1 or info.st_size > MAX_ARCHIVE):
                    raise PromotionError('Archivo recibido no confiable')
                fd, temp_name = tempfile.mkstemp(prefix='.candidata-', dir=private_dir)
                digest = hashlib.sha256()
                copied = 0
                with os.fdopen(fd, 'wb') as dest:
                    for block in iter(lambda: source.read(1024 * 1024), b''):
                        copied += len(block)
                        if copied > MAX_ARCHIVE:
                            raise PromotionError('Archivo recibido excede el límite')
                        digest.update(block)
                        dest.write(block)
                    dest.flush()
                    os.fsync(dest.fileno())
                if copied != info.st_size or digest.hexdigest() != candidate.archive_sha256:
                    raise PromotionError('La huella de los bytes recibidos no coincide')
            verify(temp_name, service=candidate.service, source_sha=candidate.source_sha,
                   expected_archive_sha=candidate.archive_sha256, expected_image_id=candidate.image_id)
            target = private_dir / (candidate.archive_sha256 + '.tgz')
            # No reemplaza una candidata existente; el directorio no es escribible por el receptor.
            os.link(temp_name, target, follow_symlinks=False)
            os.unlink(temp_name)
            temp_name = None
            return target
        finally:
            if temp_name is not None:
                os.unlink(temp_name)
    except OSError as error:
        raise PromotionError('No se pudo custodiar la candidata') from error
