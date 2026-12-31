import hashlib
import tempfile
import unittest
from pathlib import Path

from verify_migration_bundle import verify


class MigrationBundleTests(unittest.TestCase):
    def test_bundle_detects_tampering(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, bundle = root / "source", root / "bundle"
            source.mkdir()
            bundle.mkdir()
            manifest = b'{"version":1,"baseline":"20261228020037_AddOrderAssignee","migrations":[]}'
            (source / "manifest.json").write_bytes(manifest)
            (bundle / "manifest.json").write_bytes(manifest)
            (bundle / "source-sha.txt").write_text("a" * 40 + "\n")
            checks = []
            for name in ("manifest.json", "source-sha.txt"):
                checks.append(hashlib.sha256((bundle / name).read_bytes()).hexdigest() + f"  ./{name}\n")
            (bundle / "SHA256SUMS").write_text("".join(checks))
            verify(bundle, source, "a" * 40)
            (bundle / "manifest.json").write_text("modified")
            with self.assertRaises(ValueError):
                verify(bundle, source, "a" * 40)


if __name__ == "__main__":
    unittest.main()
