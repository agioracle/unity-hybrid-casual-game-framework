import importlib.util
import json
from pathlib import Path
import shutil
import tempfile
import unittest

REPO = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('config_export', REPO / 'Sources/ConfigSource/export_configs.py')
g = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(g)


class ConfigGenerationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        for path in [g.SOURCE, g.GENERATED, g.DATA]:
            shutil.copytree(REPO / path, self.root / path, dirs_exist_ok=True)

    def snapshot(self):
        return {p.relative_to(self.root).as_posix(): (p.read_bytes(), p.stat().st_mtime_ns)
                for p in self.root.rglob('*') if p.is_file()}

    def test_repeat_generation_is_noop_and_preserves_existing_guids(self):
        before = {p: p.read_bytes() for p in self.root.rglob('*.meta')}
        g.generate(self.root)
        snapshot = self.snapshot()
        self.assertEqual([], g.generate(self.root))
        self.assertEqual(snapshot, self.snapshot())
        self.assertEqual(before, {p: p.read_bytes() for p in before})
        self.assertEqual([], g.generate(self.root, check=True))

    def test_check_detects_hand_edit_and_missing_output_without_writing(self):
        g.generate(self.root)
        file = self.root / g.GENERATED / 'GameConfigTables.cs'
        file.write_text(file.read_text() + '// accidental edit\n')
        (self.root / g.DATA / 'ConfigManifest.asset').unlink()
        snapshot = self.snapshot()
        drift = g.generate(self.root, check=True)
        self.assertIn((g.GENERATED / 'GameConfigTables.cs').as_posix(), drift)
        self.assertIn((g.DATA / 'ConfigManifest.asset').as_posix(), drift)
        self.assertEqual(snapshot, self.snapshot())

    def test_schema_change_updates_dto_and_manifest_from_one_source(self):
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        schema['records'][0]['fields'][2]['default'] = 123
        schema['tables'][0]['location'] = 'Configs/levels_v2'
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        self.assertIn('public int @bossHp = 123;', outputs[g.GENERATED / 'GameConfigTables.cs'])
        self.assertIn('"Configs/levels_v2"', outputs[g.GENERATED / 'ConfigManifest.cs'])

    def test_invalid_source_never_partially_exports(self):
        file = self.root / g.SOURCE / 'shop.json'
        data = json.loads(file.read_text()); data['offers'][0]['costAmount'] = True
        file.write_text(json.dumps(data))
        snapshot = self.snapshot()
        with self.assertRaises(ValueError): g.generate(self.root)
        self.assertEqual(snapshot, self.snapshot())

    def test_duplicate_fields_and_unsupported_types_fail(self):
        file = self.root / g.SOURCE / 'schema.json'
        original = json.loads(file.read_text())
        for change in ('duplicate', 'unsupported', 'escape'):
            schema = json.loads(json.dumps(original))
            if change == 'duplicate': schema['records'][0]['fields'].append(schema['records'][0]['fields'][0])
            if change == 'unsupported': schema['records'][0]['fields'][0]['type'] = 'Dictionary<string, int>'
            if change == 'escape': schema['tables'][0]['file'] = '../levels.json'
            file.write_text(json.dumps(schema))
            with self.assertRaises(ValueError): g.render(self.root)


if __name__ == '__main__': unittest.main()
