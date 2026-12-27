import importlib.util, json, tempfile, unittest, zipfile
from pathlib import Path
ROOT = Path(__file__).resolve().parents[3]
spec = importlib.util.spec_from_file_location("pack_mod", ROOT / "tools/github_tools/pack_mod.py")
pack_mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(pack_mod)

class PackageToolTests(unittest.TestCase):
    def test_zip_layout_manifest_and_secret_exclusion(self):
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp); source = base / "QuickSave"; source.mkdir()
            (source / "manifest.json").write_text(json.dumps({"Name":"QuickSave","Version":"1.5.1-dev.3","UniqueID":"DLX.QuickSave"}))
            (source / "QuickSave.dll").write_bytes(b"test"); (source / ".env").write_text("secret")
            out = base / "artifact.zip"
            self.assertEqual(pack_mod.build(source, out, "Mods/QuickSave"), 2)
            with zipfile.ZipFile(out) as archive:
                self.assertIn("Mods/QuickSave/manifest.json", archive.namelist())
                self.assertIn("Mods/QuickSave/QuickSave.dll", archive.namelist())
                self.assertNotIn("Mods/QuickSave/.env", archive.namelist())
                self.assertIsNone(archive.testzip())
            with self.assertRaises(ValueError): pack_mod.build(source, out, "Mods/QuickSave")

    def test_rejects_incomplete_manifest(self):
        with tempfile.TemporaryDirectory() as temp:
            source = Path(temp) / "mod"; source.mkdir(); (source / "manifest.json").write_text("{}")
            with self.assertRaises(ValueError): pack_mod.build(source, Path(temp) / "out.zip", "Mods/QuickSave")

if __name__ == "__main__": unittest.main()
