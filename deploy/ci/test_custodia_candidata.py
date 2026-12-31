import os
from pathlib import Path
import shutil
import tempfile
import unittest

from custodia_candidata import stage
from motor_promocion import Candidate, PromotionError
import test_verificar_archivo_docker as docker_fixture
from verificar_archivo_docker import InvalidImageArchive


class CustodyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.private = self.root / 'private'; self.private.mkdir(mode=0o700)
        self.incoming = self.root / 'incoming.tgz'
        self.fixture = docker_fixture.DockerArchiveTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)
        self.fixture.index_mode = True
        self.digest = self.fixture.write()
        shutil.copyfile(self.fixture.archive, self.incoming)
        self.incoming.chmod(0o600)
        self.candidate = Candidate('amas-front', self.fixture.image_id, self.digest, self.fixture.sha)

    def stage(self):
        return stage(self.candidate, self.incoming, self.private,
                     incoming_owner=os.getuid(), private_owner=os.getuid())

    def test_custody_is_separate_and_does_not_overwrite(self):
        staged = self.stage()
        original = staged.read_bytes()
        self.incoming.write_bytes(b'cambiado')
        self.assertEqual(staged.read_bytes(), original)
        self.assertEqual(staged.stat().st_mode & 0o777, 0o600)
        with self.assertRaises(PromotionError): self.stage()

    def test_bad_hash_and_bad_permissions_leave_no_file(self):
        self.incoming.write_bytes(b'alterado')
        with self.assertRaises(PromotionError): self.stage()
        self.assertEqual(list(self.private.iterdir()), [])
        self.incoming.chmod(0o644)
        with self.assertRaises(PromotionError): self.stage()

    def test_symlinks_hardlinks_and_public_private_dir_rejected(self):
        self.incoming.unlink(); self.incoming.symlink_to(self.fixture.archive)
        with self.assertRaises(PromotionError): self.stage()
        self.incoming.unlink(); shutil.copyfile(self.fixture.archive, self.incoming); self.incoming.chmod(0o600)
        os.link(self.incoming, self.root / 'other-link')
        with self.assertRaises(PromotionError): self.stage()
        (self.root / 'other-link').unlink()
        self.private.chmod(0o755)
        with self.assertRaises(PromotionError): self.stage()
        self.private.chmod(0o700)

    def test_wrong_tags_leave_no_file(self):
        self.fixture.legacy[0]['RepoTags'].append('amas-front:latest')
        self.digest = self.fixture.write()
        shutil.copyfile(self.fixture.archive, self.incoming); self.incoming.chmod(0o600)
        self.candidate = Candidate('amas-front', self.fixture.image_id, self.digest, self.fixture.sha)
        with self.assertRaises(InvalidImageArchive): self.stage()
        self.assertEqual(list(self.private.iterdir()), [])


if __name__ == '__main__':
    unittest.main()
