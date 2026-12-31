#!/usr/bin/env python3
"""Motor de promoción sin acceso propio a Docker, SSH ni bases de datos.

Requiere un adaptador confiable y verificaciones externas; no es un ejecutor de
producción y no instala credenciales ni configura servidores.
"""
from dataclasses import dataclass
import re


class PromotionError(RuntimeError):
    pass


class RollbackError(PromotionError):
    pass


@dataclass(frozen=True)
class Candidate:
    service: str
    image_id: str
    archive_sha256: str
    source_sha: str

    def validate(self):
        if self.service not in ('amas-api', 'amas-front'):
            raise PromotionError('Servicio no autorizado')
        if not re.fullmatch(r'sha256:[0-9a-f]{64}', self.image_id):
            raise PromotionError('Identificador de imagen inválido')
        if not re.fullmatch(r'[0-9a-f]{64}', self.archive_sha256):
            raise PromotionError('Huella de archivo inválida')
        if not re.fullmatch(r'[0-9a-f]{40}', self.source_sha):
            raise PromotionError('Revisión de origen inválida')


def promote(candidate, adapter):
    """Orquesta controles bajo bloqueo y revierte cualquier activación fallida.

    El adaptador debe verificar evidencia real, mantener inmutable el artefacto
    y conservar configuración e imagen previas. Un resultado exitoso no prueba
    por sí mismo la seguridad del adaptador ni la recuperación de la base.
    """
    candidate.validate()
    with adapter.exclusive_lock():
        if not adapter.verify_provenance(candidate):
            raise PromotionError('Procedencia no verificada')
        if not adapter.verify_backup():
            raise PromotionError('Respaldo requerido no verificado')
        if not adapter.verify_baseline(candidate.service):
            raise PromotionError('Configuración cambió o no está aprobada')
        previous = adapter.snapshot(candidate.service)
        if not previous:
            raise PromotionError('No se pudo conservar la versión anterior')
        if not adapter.verify_and_load(candidate):
            raise PromotionError('Imagen o huella inválidas')
        # Se vuelve a revisar la configuración después de cargar y antes de tocar el servicio.
        if not adapter.verify_baseline(candidate.service):
            raise PromotionError('Configuración cambió antes de activar')
        try:
            # La activación puede fallar después de modificar el contenedor.
            adapter.activate(candidate.service, candidate.image_id)
            if not adapter.check_running(candidate.service, candidate.image_id):
                raise PromotionError('Imagen activa o salud incorrectas')
        except BaseException as error:
            try:
                adapter.restore(candidate.service, previous)
                if not adapter.check_restored(candidate.service, previous):
                    raise RollbackError('La versión anterior no recuperó su estado esperado')
            except BaseException as rollback:
                raise RollbackError('Falló la reversión; requiere atención operativa') from rollback
            raise PromotionError('La promoción falló; se recuperó la versión anterior') from error
    return 'promovida'
