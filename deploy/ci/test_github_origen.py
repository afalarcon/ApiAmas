import hashlib
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import urllib.error
import urllib.request
import zipfile

from controles_promocion import ControlError
from github_origen import GitHubGuardedAdapter, GitHubReader, verified_github_evidence
from motor_promocion import Candidate, promote
from test_motor_promocion import Adapter


class Reader:
    def __init__(self, root, candidate):
        self.candidate = candidate
        self.zip = root / 'fixture.zip'
        with zipfile.ZipFile(self.zip, 'w') as z:
            z.writestr('image.tar.gz', b'fixture')
            z.writestr('image.tar.gz.sha256', candidate.archive_sha256 + '  image.tar.gz\n')
            z.writestr('image-id.txt', candidate.image_id + '\n')
            z.writestr('source-sha.txt', candidate.source_sha + '\n')
        self.item = {'id': 123, 'name': f'amas-api-image-{candidate.source_sha}-1', 'expired': False,
                     'workflow_run': {'id': 7}, 'digest': 'sha256:' + hashlib.sha256(self.zip.read_bytes()).hexdigest()}
        self.record = {'id': 7, 'repository': {'full_name': 'afalarcon/ApiAmas'},
                       'head_repository': {'full_name': 'afalarcon/ApiAmas'}, 'head_sha': candidate.source_sha,
                       'event': 'push', 'head_branch': 'main', 'path': '.github/workflows/api-ci.yml',
                       'status': 'completed', 'conclusion': 'success', 'run_attempt': 1}
        self.mains = [candidate.source_sha, candidate.source_sha]
    def run(self, repo, run_id): return self.record
    def main(self, repo): return self.mains.pop(0)
    def artifacts(self, repo, run_id): return [self.item]
    def download(self, repo, artifact_id, destination): destination.write_bytes(self.zip.read_bytes())


class OriginTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.c = Candidate('amas-api', 'sha256:' + 'a'*64, hashlib.sha256(b'fixture').hexdigest(), 'b'*40)
        self.reader = Reader(self.root, self.c)

    def test_verified_data_lives_only_in_context(self):
        with verified_github_evidence(self.c, 7, 1, reader=self.reader, private_dir=self.root) as evidence:
            path = evidence['zip_path']; self.assertTrue(path.is_file()); self.assertEqual(evidence['repo'], 'afalarcon/ApiAmas')
        self.assertFalse(path.exists())

    def test_rejects_main_changes_and_pr(self):
        self.reader.mains = ['b'*40, 'c'*40]
        with self.assertRaises(ControlError):
            with verified_github_evidence(self.c, 7, 1, reader=self.reader, private_dir=self.root): pass
        self.reader.mains = ['b'*40, 'b'*40]; self.reader.record['event'] = 'pull_request'
        with self.assertRaises(ControlError):
            with verified_github_evidence(self.c, 7, 1, reader=self.reader, private_dir=self.root): pass

    def test_download_does_not_forward_token(self):
        class Response:
            def __enter__(self): return self
            def __exit__(self, *args): pass
            def read(self, n): return b''
        class Opener:
            def open(self, request, timeout):
                self.request = request; return Response()
        client = GitHubReader('test-secret'); opener = Opener(); client._opener = opener
        with patch.object(client, '_api', return_value='https://example.com/signed?token=fixture'):
            client.download('afalarcon/ApiAmas', 123, self.root/'out.zip')
        self.assertIsNone(opener.request.get_header('Authorization'))

    def test_rejects_insecure_download_redirect(self):
        client = GitHubReader('test-secret')
        with patch.object(client, '_api', return_value='http://example.com/unsafe'):
            with self.assertRaises(ControlError): client.download('afalarcon/ApiAmas', 123, self.root/'out.zip')

    def test_engine_uses_verified_github_context_under_lock(self):
        delegate = Adapter()
        guarded = GitHubGuardedAdapter(delegate, self.c, 7, 1, reader=self.reader,
                                       private_dir=self.root, local_controls={})
        def authorization(candidate, **evidence):
            self.assertEqual(delegate.calls, ['lock'])
            self.assertTrue(evidence['zip_path'].is_file())
        with patch('github_origen.authorize', side_effect=authorization):
            self.assertEqual(promote(self.c, guarded), 'promovida')
        self.assertEqual(delegate.calls[-1], 'unlock')


if __name__ == '__main__': unittest.main()
