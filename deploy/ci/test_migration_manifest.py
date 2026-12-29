import hashlib
import json
import tempfile
import unittest
from pathlib import Path

from verify_migration_manifest import BASELINE, validate


class MigrationManifestTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.directory = Path(self.temp.name)
        self.data = {"version": 1, "baseline": BASELINE, "migrations": []}

    def write(self):
        (self.directory / "manifest.json").write_text(json.dumps(self.data), encoding="utf-8")

    def test_empty_inventory_is_valid(self):
        self.write()
        self.assertEqual(validate(self.directory), [])

    def test_matching_incremental_is_valid(self):
        contents = b"-- reviewed fixture\n"
        identifier = "20270101000000_AddExample"
        (self.directory / f"{identifier}.sql").write_bytes(contents)
        self.data["migrations"] = [{"id": identifier, "file": f"{identifier}.sql", "sha256": hashlib.sha256(contents).hexdigest()}]
        self.write()
        self.assertEqual(len(validate(self.directory)), 1)

    def test_unregistered_or_modified_sql_is_rejected(self):
        identifier = "20270101000000_AddExample"
        (self.directory / f"{identifier}.sql").write_text("fixture", encoding="utf-8")
        self.write()
        with self.assertRaises(ValueError): validate(self.directory)
        self.data["migrations"] = [{"id": identifier, "file": f"{identifier}.sql", "sha256": "0" * 64}]
        self.write()
        with self.assertRaises(ValueError): validate(self.directory)

    def test_path_traversal_and_old_baseline_are_rejected(self):
        self.data["migrations"] = [{"id": "20270101000000_AddExample", "file": "../outside.sql", "sha256": "0" * 64}]
        self.write()
        with self.assertRaises(ValueError): validate(self.directory)
        self.data["migrations"] = []
        self.data["baseline"] = "unexpected"
        self.write()
        with self.assertRaises(ValueError): validate(self.directory)


if __name__ == "__main__":
    unittest.main()
