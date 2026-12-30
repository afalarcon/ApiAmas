import datetime as dt
import json
import os
from pathlib import Path
import tempfile
import unittest

from autorizacion_promocion import InvalidGrant, read_trusted, validate_grant
from motor_promocion import Candidate


class GrantTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.path = self.root / 'grant.json'
        self.candidate = Candidate('amas-api', 'sha256:' + 'a' * 64, 'b' * 64, 'c' * 40)
        self.now = dt.datetime(2026, 12, 30, 12, 0, tzinfo=dt.timezone.utc)
        self.grant = {'schema': 1, 'service': 'amas-api', 'source_sha': 'c' * 40,
                      'image_id': 'sha256:' + 'a' * 64, 'archive_sha256': 'b' * 64,
                      'run_id': 10, 'run_attempt': 1, 'baseline_sha256': 'd' * 64,
                      'backup_reference_sha256': 'e' * 64, 'backup_verified_at': '2026-12-30T10:00:00Z',
                      'approved_at': '2026-12-30T11:45:00Z', 'expires_at': '2026-12-30T12:30:00Z'}
        self.write(json.dumps(self.grant))

    def write(self, value):
        self.path.write_text(value)
        self.path.chmod(0o600)

    def read(self):
        return read_trusted(self.path, trusted_root=self.root, owner_uid=os.getuid())

    def validate(self, grant):
        return validate_grant(grant, self.candidate, expected_run=10, expected_attempt=1,
                              baseline_sha256='d' * 64, now=self.now,
                              max_approval_window=dt.timedelta(hours=1), max_backup_age=dt.timedelta(hours=24))

    def test_valid_permission(self):
        self.assertTrue(self.validate(self.read()))

    def test_rejects_changed_scope_and_stale_evidence(self):
        for field, value in (('service', 'amas-front'), ('source_sha', 'f' * 40),
                             ('image_id', 'sha256:' + 'f' * 64), ('archive_sha256', 'f' * 64),
                             ('baseline_sha256', 'f' * 64), ('backup_reference_sha256', 'invalid'),
                             ('run_id', 11), ('run_attempt', 2), ('expires_at', '2026-12-30T11:59:00Z'),
                             ('approved_at', '2026-12-30T12:01:00Z'),
                             ('backup_verified_at', '2026-12-28T10:00:00Z')):
            with self.subTest(field=field), self.assertRaises(InvalidGrant):
                self.validate(dict(self.grant, **{field: value}))

    def test_rejects_wrong_permissions_duplicate_or_symlink(self):
        self.path.chmod(0o644)
        with self.assertRaises(InvalidGrant): self.read()
        self.write('{"schema": 1, "schema": 1}')
        with self.assertRaises(InvalidGrant): self.read()
        self.path.unlink()
        self.path.symlink_to('/etc/hosts')
        with self.assertRaises(InvalidGrant): self.read()

    def test_rejects_hardlinks_and_writable_directory(self):
        os.link(self.path, self.root / 'hardlink')
        with self.assertRaises(InvalidGrant): self.read()
        (self.root / 'hardlink').unlink()
        self.root.chmod(0o777)
        with self.assertRaises(InvalidGrant): self.read()
        self.root.chmod(0o700)

    def test_rejects_nested_and_escape_paths(self):
        with self.assertRaises(InvalidGrant):
            read_trusted(self.root / '..' / 'grant.json', trusted_root=self.root, owner_uid=os.getuid())


if __name__ == '__main__':
    unittest.main()
