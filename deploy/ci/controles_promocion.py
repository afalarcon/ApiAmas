#!/usr/bin/env python3
"""Controles aislados; no obtiene credenciales ni activa producción.

Las respuestas GitHub, ZIP y evidencia de respaldo deben obtenerse por canales
independientes y confiables. No aceptar estos objetos de un cliente SSH. La
instalación debe fijar repositorio, rutas, propietario y políticas, y proteger
sus directorios padres. Este módulo no proporciona ese canal ni instalador.
"""
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import zipfile

from autorizacion_promocion import InvalidGrant, read_trusted, timestamp, validate_grant
from motor_promocion import PromotionError


class ControlError(PromotionError):
    pass


def verify_origin(candidate, *, repo, run_id, attempt, run, main_sha, artifact, zip_path):
    """Valida datos obtenidos directamente de GitHub y bytes del ZIP descargado.

    run, main_sha, artifact y zip_path DEBEN proceder de un cliente GitHub
    autenticado con TLS y consulta al run e ID concretos, no del solicitante.
    """
    candidate.validate()
    if not re.fullmatch(r'[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+', repo):
        raise ControlError('Repositorio inválido')
    if type(run_id) is not int or run_id < 1 or type(attempt) is not int or attempt < 1:
        raise ControlError('Ejecución inválida')
    prefix = 'api' if candidate.service == 'amas-api' else 'frontend'
    image_prefix = 'amas-api' if prefix == 'api' else 'amas-front'
    expected_name = f'{image_prefix}-image-{candidate.source_sha}-{attempt}'
    if (not isinstance(run, dict) or run.get('id') != run_id or
        run.get('repository', {}).get('full_name') != repo or
        run.get('head_repository', {}).get('full_name') != repo or
        run.get('head_sha') != candidate.source_sha or main_sha != candidate.source_sha or
        run.get('event') != 'push' or run.get('head_branch') != 'main' or
        run.get('path') != f'.github/workflows/{prefix}-ci.yml' or
        run.get('status') != 'completed' or run.get('conclusion') != 'success' or
        type(run.get('run_attempt')) is not int or run['run_attempt'] != attempt):
        raise ControlError('Procedencia de ejecución inválida')
    if (not isinstance(artifact, dict) or artifact.get('name') != expected_name or
        artifact.get('expired') is not False or
        artifact.get('workflow_run', {}).get('id') != run_id or
        not isinstance(artifact.get('digest'), str) or
        not re.fullmatch(r'sha256:[0-9a-f]{64}', artifact['digest'])):
        raise ControlError('Metadatos del artefacto inválidos')
    digest = hashlib.sha256()
    try:
        with open(zip_path, 'rb') as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b''):
                digest.update(block)
        if 'sha256:' + digest.hexdigest() != artifact['digest']:
            raise ControlError('La huella del ZIP no coincide con GitHub')
        with zipfile.ZipFile(zip_path) as archive:
            entries = archive.infolist()
            expected = {'image.tar.gz', 'image.tar.gz.sha256', 'image-id.txt', 'source-sha.txt'}
            if len(entries) != 4 or {item.filename for item in entries} != expected:
                raise ControlError('Contenido del artefacto inválido')
            for item in entries:
                mode = item.external_attr >> 16
                if item.is_dir() or (stat.S_IFMT(mode) not in (0, stat.S_IFREG)):
                    raise ControlError('Entrada de artefacto no permitida')
            if any(archive.getinfo(name).file_size > 256 for name in expected - {'image.tar.gz'}):
                raise ControlError('Metadatos demasiado grandes')
            image_info = archive.getinfo('image.tar.gz')
            if image_info.file_size < 1 or image_info.file_size > 512 * 1024 * 1024:
                raise ControlError('Imagen fuera de límite')
            if (archive.read('image-id.txt').decode('ascii').strip() != candidate.image_id or
                archive.read('source-sha.txt').decode('ascii').strip() != candidate.source_sha or
                archive.read('image.tar.gz.sha256').decode('ascii').strip() != candidate.archive_sha256 + '  image.tar.gz'):
                raise ControlError('Metadatos no corresponden a la candidata')
            image_hash = hashlib.sha256()
            with archive.open(image_info) as image:
                for block in iter(lambda: image.read(1024 * 1024), b''):
                    image_hash.update(block)
            if image_hash.hexdigest() != candidate.archive_sha256:
                raise ControlError('Imagen diferente del artefacto')
    except (OSError, UnicodeError, zipfile.BadZipFile, RuntimeError) as error:
        if isinstance(error, ControlError):
            raise
        raise ControlError('No se pudo comprobar el artefacto') from error
    return True


def verify_backup(grant, receipt, *, now, max_age):
    """Comprueba un acta externa confiable, no restaura ni abre el respaldo."""
    fields = {'schema', 'backup_reference_sha256', 'created_at', 'verified_at', 'encrypted',
              'database_restore_tested', 'media_hash_verified'}
    if not isinstance(receipt, dict) or set(receipt) != fields or type(receipt['schema']) is not int or receipt['schema'] != 1:
        raise ControlError('Evidencia de respaldo inválida')
    if (receipt['backup_reference_sha256'] != grant['backup_reference_sha256'] or
        receipt['verified_at'] != grant['backup_verified_at'] or
        any(receipt[key] is not True for key in ('encrypted', 'database_restore_tested', 'media_hash_verified'))):
        raise ControlError('Respaldo no corresponde o no está verificado')
    verified = timestamp(receipt['verified_at'])
    created = timestamp(receipt['created_at'])
    if now.tzinfo is None or now.utcoffset() != dt.timedelta(0) or not isinstance(max_age, dt.timedelta) or max_age <= dt.timedelta(0):
        raise ControlError('Política de respaldo inválida')
    if not created <= verified <= now or now - created > max_age:
        raise ControlError('Evidencia de respaldo vencida')
    return True


def consume_once(grant, *, ledger_dir, owner_uid=0):
    """Registra de forma atómica y persistente el consumo exacto de un permiso.

    Se consume antes de los efectos; un fallo posterior exige un permiso nuevo.
    No borrar el registro para reintentar. El directorio y sus padres son de
    instalación confiable y deben permanecer fuera del control del solicitante.
    """
    root = Path(ledger_dir)
    if not root.is_absolute():
        raise ControlError('Directorio de consumo inválido')
    token = hashlib.sha256(json.dumps(grant, sort_keys=True, separators=(',', ':'), ensure_ascii=True).encode()).hexdigest()
    flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW | getattr(os, 'O_CLOEXEC', 0)
    try:
        directory = os.open(root, flags)
        try:
            info = os.fstat(directory)
            if not stat.S_ISDIR(info.st_mode) or info.st_uid != owner_uid or stat.S_IMODE(info.st_mode) != 0o700:
                raise ControlError('Registro de consumo no confiable')
            fd = os.open(token, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW,
                         0o600, dir_fd=directory)
            try:
                os.fsync(fd)
            finally:
                os.close(fd)
            os.fsync(directory)
        finally:
            os.close(directory)
    except OSError as error:
        raise ControlError('Permiso ya consumido o registro inaccesible') from error
    return token


def authorize(candidate, *, grant_path, receipt_path, trusted_root, ledger_dir, owner_uid,
              repo, run_id, attempt, run, main_sha, artifact, zip_path, baseline_sha256,
              now, max_approval_window, max_backup_age):
    """Solo autoriza tras comprobar evidencia independiente y consumir permiso."""
    try:
        grant = read_trusted(grant_path, trusted_root=trusted_root, owner_uid=owner_uid)
        receipt = read_trusted(receipt_path, trusted_root=trusted_root, owner_uid=owner_uid)
        validate_grant(grant, candidate, expected_run=run_id, expected_attempt=attempt,
                       baseline_sha256=baseline_sha256, now=now,
                       max_approval_window=max_approval_window, max_backup_age=max_backup_age)
        verify_backup(grant, receipt, now=now, max_age=max_backup_age)
        verify_origin(candidate, repo=repo, run_id=run_id, attempt=attempt, run=run,
                      main_sha=main_sha, artifact=artifact, zip_path=zip_path)
        return consume_once(grant, ledger_dir=ledger_dir, owner_uid=owner_uid)
    except InvalidGrant as error:
        raise ControlError('Permiso o evidencia inválida') from error


class GuardedAdapter:
    """Conecta el control al motor; requiere un adaptador real aún no instalado.

    evidence_factory debe obtener evidencia por canales confiables dentro del
    bloqueo del motor. La interfaz no autentica por sí misma ese proveedor.
    """
    def __init__(self, delegate, evidence_factory):
        self._delegate = delegate
        self._evidence_factory = evidence_factory

    def __getattr__(self, name):
        return getattr(self._delegate, name)

    def verify_provenance(self, candidate):
        authorize(candidate, **self._evidence_factory(candidate))
        return self._delegate.verify_provenance(candidate)
