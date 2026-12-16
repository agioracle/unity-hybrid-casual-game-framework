import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common.platform_sdk import sdk_inputs
from common.project_files import inventory
from verification.verify_sample import INPUTS, PACKAGES, ROOT, check_sources, stage


class SampleTests(unittest.TestCase):
    def test_disposable_project_and_local_packages(self):
        original = inventory(ROOT, INPUTS)
        with tempfile.TemporaryDirectory() as tmp:
            workspace = Path(tmp).resolve()
            sample = stage(ROOT, workspace)
            self.assertEqual(original, inventory(workspace, INPUTS))
            for local in ['Library', 'Temp', 'Logs', 'UserSettings', 'Tools', 'Templates',
                          'Assets/Editor/Creation', 'game-profile.json', 'IsolatedProjects']:
                self.assertFalse((sample / local).exists(), local)
            manifest = json.loads((sample / 'Packages/manifest.json').read_text())
            for package, path in PACKAGES.items():
                uri = manifest['dependencies'][package]
                folder = (sample / 'Packages' / uri.removeprefix('file:')).resolve()
                self.assertEqual(workspace / path, folder)
                self.assertEqual(package, json.loads((folder / 'package.json').read_text())['name'])
            (sample / 'Assets/Game/Scenes/Boot.unity').write_text('scratch')
            (sample / 'Assets/Template').mkdir()
            with self.assertRaisesRegex(ValueError, 'duplicate'):
                check_sources(workspace, ROOT)
        self.assertEqual(original, inventory(ROOT, INPUTS))
        self.assertFalse(workspace.exists())

    def test_douyin_drops_only_the_obsolete_editor_plugin(self):
        with tempfile.TemporaryDirectory() as tmp:
            source = Path(tmp).resolve()
            manifest = source / 'Packages/com.bytedance.starksdk/package.json'
            manifest.parent.mkdir(parents=True)
            for version, legacy in [('6.1.9', True), ('6.2.0', False), ('6.9.7', False)]:
                manifest.write_text(json.dumps({'version': version}))
                paths = sdk_inputs(source, 'douyin')
                self.assertEqual(legacy, 'Packages/com.bytedance.starksdk.unitytools' in paths)
                self.assertIn('Packages/com.bytedance.starksdk', paths)
                self.assertIn('Assets/Editor/StarkBuilderSetting.asset', paths)

    def test_rejects_manifest_drift_before_launch(self):
        with tempfile.TemporaryDirectory() as tmp:
            workspace = Path(tmp).resolve()
            sample = stage(ROOT, workspace)
            path = sample / 'Packages/manifest.json'
            manifest = json.loads(path.read_text())
            manifest['dependencies']['com.hcgf.framework'] = 'file:/other'
            path.write_text(json.dumps(manifest))
            with self.assertRaisesRegex(ValueError, 'manifest'):
                check_sources(workspace, ROOT)
