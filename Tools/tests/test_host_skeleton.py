"""Check the clean checkout and disposable starter outputs without initializing the host."""
from pathlib import Path
import json
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from create_game import pristine
from creation.generator import GAME, ROOT, generate, project_plan, validate_files


class HostSkeletonTests(unittest.TestCase):
    def test_host_has_only_camera_scene(self):
        expected = {'Scenes', 'Scenes.meta', 'Scenes/Boot.unity', 'Scenes/Boot.unity.meta'}
        game = ROOT / GAME
        self.assertEqual(expected, {p.relative_to(game).as_posix() for p in game.rglob('*') if p.name != '.DS_Store'})
        self.assertEqual({str(GAME / p) for p in expected if p != 'Scenes'},
                         {p for p in pristine() if p.startswith('Assets/Game/')})
        scene = (game / 'Scenes/Boot.unity').read_text()
        self.assertEqual(1, scene.count('\nGameObject:\n'))
        self.assertIn('\nCamera:\n', scene)
        self.assertNotIn('MonoBehaviour:', scene)

    def test_settings_seeds_match_sample_and_keep_downloads_opt_in(self):
        for suffix, concurrency in [('App', 8), ('MiniGame', 6)]:
            path = Path('Assets/Settings') / f'FrameworkSettings_{suffix}.asset'
            text = (ROOT / path).read_text()
            self.assertEqual(text, (ROOT / 'Samples' / path).read_text())
            fields = {key.strip(): value.strip() for key, value in
                      (line.split(':', 1) for line in text.splitlines() if ':' in line)}
            for key in ('hostServer', 'fallbackHostServer'):
                self.assertEqual('', fields[key])
            for key in ('downloadAllOnBootForApp', 'releaseAdsPolicy', 'releaseIapPolicy', 'mockRewardedResult'):
                self.assertEqual('0', fields[key])
            for key in ('bootDownloadTags', 'requiredRewardedPlacements', 'requiredInterstitialPlacements'):
                self.assertEqual('[]', fields[key])
            self.assertEqual(str(concurrency), fields['maxConcurrentDownloads'])
            self.assertIn('sensitiveHeaders:\n    - Authorization\n    - Cookie\n    - X-API-Key', text)

    def test_host_rejects_config_writes(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'Sources/ConfigSource'
            shutil.copytree(ROOT / 'Sources/ConfigSource', source, ignore=shutil.ignore_patterns('Luban', '__pycache__'))
            (root / 'Tools/creation').mkdir(parents=True)
            (root / 'Tools/creation/host-seed.json').write_text('{}')
            for args in (['export_configs.py'], ['prepare_excel.py', '--to', 'excel']):
                result = subprocess.run([sys.executable, str(source / args[0]), *args[1:]], cwd=root,
                                        capture_output=True, text=True)
                self.assertNotEqual(0, result.returncode)
                self.assertIn('Create Game', result.stderr)
                self.assertFalse((root / GAME).exists())

    def test_generated_scene_and_metadata(self):
        with tempfile.TemporaryDirectory() as temp:
            for kind in ('none', 'json'):
                project = generate(Path(temp) / kind, project_plan('com.test.host', platform='Shared', config=kind))
                game = project / GAME
                scene = (game / 'Scenes/Boot.unity').read_text()
                self.assertIn('m_Name: Bootstrap', scene)
                self.assertEqual((ROOT / GAME / 'Scenes/Boot.unity.meta').read_bytes(),
                                 (game / 'Scenes/Boot.unity.meta').read_bytes())
                for rel in ('Bootstrap/GameLifetimeScope.cs', 'Art/Fonts/DouyinSansBold.ttf'):
                    guid = (game / (rel + '.meta')).read_text().split('guid: ')[1].splitlines()[0]
                    self.assertIn(guid, scene)
                self.assertEqual(kind == 'json', 'configManifest:' in scene)
                self.assertTrue((game / 'Core/AssemblyInfo.cs').exists())
                core = json.loads((game / 'Core/Game.Core.asmdef').read_text())
                self.assertEqual(kind == 'json', 'HCGF.Config' in core['references'])
                for asm in ('Features/Game.Features', 'Bootstrap/Game.Bootstrap', 'Tests/PlayMode/Game.Tests.PlayMode'):
                    self.assertIn('Game.Core', json.loads((game / (asm + '.asmdef')).read_text())['references'])
                for rel in ('Core/Configs', 'Data', 'Bootstrap/GameConfigBootStep.cs'):
                    self.assertEqual(kind == 'json', (game / rel).exists())
                for script in game.rglob('*.cs'):
                    self.assertNotRegex(script.read_text(), r'@[A-Z_]+@')
                if kind == 'json':
                    report = subprocess.check_output([sys.executable, str(project / 'Sources/ConfigSource/export_configs.py'),
                                                      '--check', '--bindings'])
                    self.assertEqual(3, len(json.loads(report)['bindings']))
                (game / 'Tests.meta').unlink()
                with self.assertRaisesRegex(ValueError, 'Missing game metadata'):
                    validate_files(project)
