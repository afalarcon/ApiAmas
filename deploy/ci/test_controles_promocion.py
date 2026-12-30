import concurrent.futures
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import tempfile
import unittest
import zipfile

from controles_promocion import ControlError, GuardedAdapter, authorize, consume_once
from motor_promocion import Candidate, promote
from test_motor_promocion import Adapter


class ControlsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.ledger = self.root / 'ledger'; self.ledger.mkdir(mode=0o700)
        self.now = dt.datetime(2026, 12, 30, 12, tzinfo=dt.timezone.utc)
        self.data = b'example image, not loaded'
        sha = hashlib.sha256(self.data).hexdigest()
        self.candidate = Candidate('amas-api', 'sha256:' + 'a'*64, sha, 'b'*40)
        self.grant = {'schema': 1, 'service': 'amas-api', 'source_sha': 'b'*40,
                      'image_id': 'sha256:' + 'a'*64, 'archive_sha256': sha,
                      'run_id': 7, 'run_attempt': 1, 'baseline_sha256': 'c'*64,
                      'backup_reference_sha256': 'd'*64, 'backup_verified_at': '2026-12-30T10:00:00Z',
                      'approved_at': '2026-12-30T11:45:00Z', 'expires_at': '2026-12-30T12:30:00Z'}
        self.receipt = {'schema': 1, 'backup_reference_sha256': 'd'*64, 'created_at': '2026-12-30T09:00:00Z', 'verified_at': '2026-12-30T10:00:00Z',
                        'encrypted': True, 'database_restore_tested': True, 'media_hash_verified': True}
        self.run = {'id': 7, 'repository': {'full_name': 'owner/repo'}, 'head_repository': {'full_name': 'owner/repo'},
                    'head_sha': 'b'*40, 'event': 'push', 'head_branch': 'main', 'status': 'completed',
                    'conclusion': 'success', 'path': '.github/workflows/api-ci.yml', 'run_attempt': 1}
        self.zip = self.root / 'artifact.zip'
        self.make_zip()
        self.artifact = {'name': 'amas-api-image-' + 'b'*40 + '-1', 'expired': False,
                         'workflow_run': {'id': 7}, 'digest': 'sha256:' + hashlib.sha256(self.zip.read_bytes()).hexdigest()}
        self.write('grant.json', self.grant); self.write('backup.json', self.receipt)

    def make_zip(self):
        with zipfile.ZipFile(self.zip, 'w') as z:
            z.writestr('image.tar.gz', self.data)
            z.writestr('image.tar.gz.sha256', self.candidate.archive_sha256 + '  image.tar.gz\n')
            z.writestr('source-sha.txt', self.candidate.source_sha + '\n')
            z.writestr('image-id.txt', self.candidate.image_id + '\n')

    def write(self, name, value):
        path = self.root / name
        path.write_text(json.dumps(value)); path.chmod(0o600)

    def call(self, **overrides):
        args = dict(candidate=self.candidate, grant_path=self.root/'grant.json', receipt_path=self.root/'backup.json',
                    trusted_root=self.root, ledger_dir=self.ledger, owner_uid=os.getuid(), repo='owner/repo',
                    run_id=7, attempt=1, run=self.run, main_sha='b'*40, artifact=self.artifact, zip_path=self.zip,
                    baseline_sha256='c'*64, now=self.now, max_approval_window=dt.timedelta(hours=1),
                    max_backup_age=dt.timedelta(hours=24))
        args.update(overrides)
        return authorize(**args)

    def test_success_then_replay_is_rejected(self):
        self.assertEqual(len(self.call()), 64)
        with self.assertRaises(ControlError): self.call()

    def test_changed_origin_or_content_fails_before_consumption(self):
        for run in (dict(self.run, event='pull_request'), dict(self.run, run_attempt=2),
                    dict(self.run, conclusion='failure'), dict(self.run, head_sha='f'*40)):
            with self.subTest(run=run), self.assertRaises(ControlError): self.call(run=run)
        with self.assertRaises(ControlError): self.call(main_sha='f'*40)
        with self.assertRaises(ControlError): self.call(artifact=dict(self.artifact, expired=True))
        self.zip.write_bytes(self.zip.read_bytes() + b'modified')
        with self.assertRaises(ControlError): self.call()
        self.assertEqual(list(self.ledger.iterdir()), [])

    def test_rejects_wrong_image_even_when_zip_digest_matches(self):
        self.data = b'different content'
        self.make_zip()
        artifact = dict(self.artifact, digest='sha256:' + hashlib.sha256(self.zip.read_bytes()).hexdigest())
        with self.assertRaises(ControlError): self.call(artifact=artifact)
        self.assertEqual(list(self.ledger.iterdir()), [])

    def test_rejects_unverified_or_stale_backup_and_unsafe_receipt(self):
        self.write('backup.json', dict(self.receipt, database_restore_tested=False))
        with self.assertRaises(ControlError): self.call()
        self.write('backup.json', dict(self.receipt, backup_reference_sha256='f'*64))
        with self.assertRaises(ControlError): self.call()
        self.write('backup.json', dict(self.receipt, created_at='2026-12-28T10:00:00Z'))
        with self.assertRaises(ControlError): self.call()
        self.write('backup.json', self.receipt)
        (self.root/'backup.json').chmod(0o644)
        with self.assertRaises(ControlError): self.call()
        self.assertEqual(list(self.ledger.iterdir()), [])

    def test_simultaneous_consumption_has_one_winner(self):
        def attempt(_):
            try:
                consume_once(self.grant, ledger_dir=self.ledger, owner_uid=os.getuid())
                return True
            except ControlError:
                return False
        with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
            results = list(pool.map(attempt, range(16)))
        self.assertEqual(sum(results), 1)

    def test_rejects_unprotected_ledger(self):
        self.ledger.chmod(0o755)
        with self.assertRaises(ControlError): self.call()

    def test_motor_is_guarded_and_replay_never_activates(self):
        args = dict(grant_path=self.root/'grant.json', receipt_path=self.root/'backup.json',
                    trusted_root=self.root, ledger_dir=self.ledger, owner_uid=os.getuid(), repo='owner/repo',
                    run_id=7, attempt=1, run=self.run, main_sha='b'*40, artifact=self.artifact, zip_path=self.zip,
                    baseline_sha256='c'*64, now=self.now, max_approval_window=dt.timedelta(hours=1),
                    max_backup_age=dt.timedelta(hours=24))
        first = Adapter()
        self.assertEqual(promote(self.candidate, GuardedAdapter(first, lambda _: args)), 'promovida')
        self.assertIn('activate', first.calls)
        second = Adapter()
        with self.assertRaises(ControlError):
            promote(self.candidate, GuardedAdapter(second, lambda _: args))
        self.assertNotIn('activate', second.calls)

    def test_motor_rejects_unverified_backup_before_effects(self):
        self.write('backup.json', dict(self.receipt, encrypted=False))
        args = dict(grant_path=self.root/'grant.json', receipt_path=self.root/'backup.json',
                    trusted_root=self.root, ledger_dir=self.ledger, owner_uid=os.getuid(), repo='owner/repo',
                    run_id=7, attempt=1, run=self.run, main_sha='b'*40, artifact=self.artifact, zip_path=self.zip,
                    baseline_sha256='c'*64, now=self.now, max_approval_window=dt.timedelta(hours=1),
                    max_backup_age=dt.timedelta(hours=24))
        adapter = Adapter()
        with self.assertRaises(ControlError):
            promote(self.candidate, GuardedAdapter(adapter, lambda _: args))
        self.assertNotIn('load', adapter.calls)
        self.assertNotIn('activate', adapter.calls)


if __name__ == '__main__':
    unittest.main()
