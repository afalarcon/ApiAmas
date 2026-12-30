import hashlib
import fcntl
import io
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from receptor_limitado import MAX_SIZE, receive


class ReceiverTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.directory = Path(self.temp.name)
        self.payload = b'archivo ficticio de ensayo'
        self.digest = hashlib.sha256(self.payload).hexdigest()

    def test_receive_and_reject_replay(self):
        self.assertEqual(receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload)), self.digest)
        self.assertEqual((self.directory / (self.digest + '.tgz')).read_bytes(), self.payload)
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))

    def test_incomplete_extra_and_wrong_digest_leave_no_data(self):
        cases = [(b'x', 2, self.digest), (b'xx', 1, self.digest), (b'x', 1, self.digest)]
        for content, size, digest in cases:
            with self.assertRaises(ValueError):
                receive(self.directory, digest, size, io.BytesIO(content))
            self.assertEqual(sorted(p.name for p in self.directory.iterdir()), ['.lock'])

    def test_oversized_and_insecure_directory(self):
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, MAX_SIZE + 1, io.BytesIO(b''))
        self.directory.chmod(0o755)
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))

    def test_unexpected_file_and_symlink_are_rejected(self):
        (self.directory / 'extra').write_text('x')
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))
        (self.directory / 'extra').unlink()
        (self.directory / (self.digest + '.tgz')).symlink_to('/tmp')
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))

    def test_full_queue_and_concurrent_transfer_are_rejected(self):
        for number in range(3):
            (self.directory / (f'{number:064x}' + '.tgz')).write_bytes(b'x')
        with self.assertRaises(ValueError):
            receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))
        for item in self.directory.glob('*.tgz'):
            item.unlink()
        with (self.directory / '.lock').open('a') as lock:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            with self.assertRaises(BlockingIOError):
                receive(self.directory, self.digest, len(self.payload), io.BytesIO(self.payload))

    def test_forced_command_rejects_shell_injection_and_activation(self):
        script = Path(__file__).with_name('receptor_limitado.py')
        for command in ('recibir x 4; id', 'activar', 'estado; id', ''):
            environment = dict(os.environ, SSH_ORIGINAL_COMMAND=command)
            result = subprocess.run([sys.executable, str(script), '--inbox', str(self.directory)],
                                    env=environment, input=b'', capture_output=True)
            self.assertEqual(result.returncode, 2)
            self.assertEqual(result.stdout, b'')


if __name__ == '__main__':
    unittest.main()
