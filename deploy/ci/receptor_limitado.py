#!/usr/bin/env python3
"""Receptor limitado para ensayos. No ejecuta comandos ni activa imágenes."""
import argparse
import fcntl
import hashlib
import os
from pathlib import Path
import re
import signal
import stat
import sys
import tempfile


MAX_SIZE = 512 * 1024 * 1024
MAX_FILES = 3
MAX_TOTAL = 1024 * 1024 * 1024
NAME = re.compile(r'[0-9a-f]{64}\.tgz')
REQUEST = re.compile(r'recibir ([0-9a-f]{64}) ([1-9][0-9]{0,9})')


def reject(message):
    raise ValueError(message)


def secure_dir(directory):
    if not directory.is_absolute() or directory.is_symlink():
        reject('Directorio inválido')
    info = directory.stat()
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o700:
        reject('El directorio de recepción no está protegido')


def receive(directory, digest_expected, size, stream):
    if size > MAX_SIZE:
        reject('Archivo demasiado grande')
    secure_dir(directory)
    flags = os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW
    lockfd = os.open(str(directory / '.lock'), flags, 0o600)
    try:
        info = os.fstat(lockfd)
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid() or info.st_nlink != 1:
            reject('Bloqueo inválido')
        fcntl.flock(lockfd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        files = []
        with os.scandir(directory) as entries:
            for entry in entries:
                if entry.name == '.lock':
                    continue
                if not NAME.fullmatch(entry.name) or not entry.is_file(follow_symlinks=False):
                    reject('Contenido inesperado en la bandeja')
                files.append(entry.stat(follow_symlinks=False))
        if len(files) >= MAX_FILES or sum(info.st_size for info in files) + size > MAX_TOTAL:
            reject('Bandeja llena')
        destination = directory / (digest_expected + '.tgz')
        if destination.exists() or destination.is_symlink():
            reject('El archivo ya existe')
        fd, name = tempfile.mkstemp(prefix='.incoming-', dir=directory)
        try:
            digest = hashlib.sha256()
            remaining = size
            with os.fdopen(fd, 'wb') as output:
                while remaining:
                    block = stream.read(min(1024 * 1024, remaining))
                    if not block:
                        reject('Transferencia incompleta')
                    output.write(block)
                    digest.update(block)
                    remaining -= len(block)
                if stream.read(1):
                    reject('Datos adicionales inesperados')
                output.flush()
                os.fsync(output.fileno())
            if digest.hexdigest() != digest_expected:
                reject('Huella incorrecta')
            # link no reemplaza un archivo existente; la bandeja es privada.
            os.link(name, destination, follow_symlinks=False)
            os.unlink(name)
            name = None
            return digest_expected
        finally:
            if name is not None:
                os.unlink(name)
    finally:
        os.close(lockfd)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--inbox', type=Path, required=True,
                        help='Directorio privado fijado por el administrador en el comando forzado')
    args = parser.parse_args()
    request = os.environ.get('SSH_ORIGINAL_COMMAND', '')
    if request == 'estado':
        try:
            secure_dir(args.inbox)
        except (ValueError, OSError):
            print('Receptor no disponible', file=sys.stderr)
            return 1
        print('RECEPTOR_ENSAYO_LISTO')
        return 0
    match = REQUEST.fullmatch(request)
    if not match:
        print('Comando no permitido', file=sys.stderr)
        return 2
    def timeout(_signal, _frame):
        raise TimeoutError('Transferencia agotó el tiempo')
    signal.signal(signal.SIGALRM, timeout)
    signal.alarm(180)
    try:
        receipt = receive(args.inbox, match.group(1), int(match.group(2)), sys.stdin.buffer)
    except (ValueError, OSError, TimeoutError):
        print('Transferencia rechazada', file=sys.stderr)
        return 1
    finally:
        signal.alarm(0)
    print('RECIBIDO ' + receipt)
    return 0


if __name__ == '__main__':
    sys.exit(main())
