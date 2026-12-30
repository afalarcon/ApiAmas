#!/usr/bin/env python3
"""Consulta GitHub autenticado y valida una candidata; no ejecuta despliegues."""
from contextlib import contextmanager
import json
import os
from pathlib import Path
import tempfile
import urllib.error
import urllib.parse
import urllib.request

from controles_promocion import ControlError, authorize, verify_origin

API = 'https://api.github.com'
REPOS = {'amas-api': 'afalarcon/ApiAmas', 'amas-front': 'afalarcon/FrontEndAmas'}
MAX_JSON = 2 * 1024 * 1024
MAX_ZIP = 550 * 1024 * 1024


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class GitHubReader:
    """Token de solo lectura; nunca se envía al host de descarga redirigido."""
    def __init__(self, token):
        if not isinstance(token, str) or not token or '\n' in token or '\r' in token:
            raise ControlError('Credencial de lectura inválida')
        self._token = token
        self._opener = urllib.request.build_opener(NoRedirect())

    def _api(self, path, *, redirect=False):
        request = urllib.request.Request(API + path, headers={
            'Accept': 'application/vnd.github+json', 'Authorization': 'Bearer ' + self._token,
            'X-GitHub-Api-Version': '2022-11-28', 'User-Agent': 'amas-ci-verifier'})
        try:
            with self._opener.open(request, timeout=30) as response:
                raw = response.read(MAX_JSON + 1)
                if len(raw) > MAX_JSON:
                    raise ControlError('Respuesta GitHub demasiado grande')
                return json.loads(raw)
        except urllib.error.HTTPError as error:
            if redirect and error.code in (302, 303, 307, 308):
                return error.headers.get('Location')
            raise ControlError('GitHub rechazó la consulta') from None
        except (OSError, ValueError, UnicodeError):
            raise ControlError('No se pudo consultar GitHub') from None

    def run(self, repo, run_id):
        return self._api(f'/repos/{repo}/actions/runs/{run_id}')

    def main(self, repo):
        value = self._api(f'/repos/{repo}/git/ref/heads/main')
        return value.get('object', {}).get('sha')

    def artifacts(self, repo, run_id):
        artifacts = []
        for page in range(1, 11):
            data = self._api(f'/repos/{repo}/actions/runs/{run_id}/artifacts?per_page=100&page={page}')
            batch = data.get('artifacts')
            if not isinstance(batch, list):
                raise ControlError('Lista de artefactos inválida')
            artifacts.extend(batch)
            if len(batch) < 100:
                return artifacts
        raise ControlError('Demasiados artefactos para verificar')

    def download(self, repo, artifact_id, destination):
        location = self._api(f'/repos/{repo}/actions/artifacts/{artifact_id}/zip', redirect=True)
        parsed = urllib.parse.urlsplit(location or '')
        if parsed.scheme != 'https' or not parsed.hostname or parsed.username or parsed.password or parsed.fragment:
            raise ControlError('Destino de descarga inválido')
        # Nueva solicitud sin Authorization. No se permiten redirecciones adicionales.
        request = urllib.request.Request(location, headers={'User-Agent': 'amas-ci-verifier'})
        try:
            with self._opener.open(request, timeout=60) as response, open(destination, 'xb') as output:
                total = 0
                while True:
                    block = response.read(1024 * 1024)
                    if not block:
                        break
                    total += len(block)
                    if total > MAX_ZIP:
                        raise ControlError('Artefacto demasiado grande')
                    output.write(block)
                output.flush()
                os.fsync(output.fileno())
        except (OSError, ValueError):
            raise ControlError('No se pudo descargar el artefacto') from None


@contextmanager
def verified_github_evidence(candidate, run_id, attempt, *, reader, private_dir):
    """Obtiene y verifica el ZIP en directorio privado de un instalador confiable.

    El llamador debe proteger private_dir y sus padres; reader debe ser GitHubReader
    configurado con token de lectura no accesible al solicitante de promoción.
    El ZIP existe solo dentro del contexto. No se comprueba el respaldo ni se activa.
    """
    candidate.validate()
    if type(run_id) is not int or run_id < 1 or type(attempt) is not int or attempt < 1:
        raise ControlError('Ejecución inválida')
    repo = REPOS[candidate.service]
    prefix = 'amas-api' if candidate.service == 'amas-api' else 'amas-front'
    expected = f'{prefix}-image-{candidate.source_sha}-{attempt}'
    root = Path(private_dir)
    if not root.is_absolute() or root.is_symlink() or not root.is_dir() or root.stat().st_uid != os.getuid() or root.stat().st_mode & 0o077:
        raise ControlError('Directorio de descarga no confiable')
    run = reader.run(repo, run_id)
    main_sha = reader.main(repo)
    matches = [a for a in reader.artifacts(repo, run_id) if isinstance(a, dict) and a.get('name') == expected]
    if len(matches) != 1 or type(matches[0].get('id')) is not int or matches[0]['id'] < 1:
        raise ControlError('No existe un único artefacto esperado')
    artifact = matches[0]
    with tempfile.TemporaryDirectory(prefix='github-', dir=root) as temporary:
        path = Path(temporary) / 'artifact.zip'
        reader.download(repo, artifact['id'], path)
        verify_origin(candidate, repo=repo, run_id=run_id, attempt=attempt, run=run,
                      main_sha=main_sha, artifact=artifact, zip_path=path)
        if reader.main(repo) != candidate.source_sha:
            raise ControlError('main cambió durante la verificación')
        yield {'repo': repo, 'run_id': run_id, 'attempt': attempt, 'run': run,
               'main_sha': main_sha, 'artifact': artifact, 'zip_path': path}


class GitHubGuardedAdapter:
    """Conecta GitHub al motor bajo su bloqueo; no implementa activación real."""
    def __init__(self, delegate, candidate, run_id, attempt, *, reader, private_dir, local_controls):
        self._delegate, self._candidate = delegate, candidate
        self._run_id, self._attempt = run_id, attempt
        self._reader, self._private_dir = reader, private_dir
        self._local_controls = dict(local_controls)
        self._evidence = None

    def __getattr__(self, name):
        return getattr(self._delegate, name)

    @contextmanager
    def exclusive_lock(self):
        with self._delegate.exclusive_lock():
            with verified_github_evidence(self._candidate, self._run_id, self._attempt,
                                          reader=self._reader, private_dir=self._private_dir) as evidence:
                self._evidence = evidence
                try:
                    yield
                finally:
                    self._evidence = None

    def verify_provenance(self, candidate):
        if self._evidence is None or candidate != self._candidate:
            raise ControlError('Candidata fuera del contexto protegido')
        authorize(candidate, **self._local_controls, **self._evidence)
        return self._delegate.verify_provenance(candidate)
