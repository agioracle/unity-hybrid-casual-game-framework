import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from create_game import generate, plan
from upgrade_game import upgrade


class GameCreationTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.profile = plan('merge', 'com.example.orchard', ['ads'], 'WeChat')
        self.source = self.root / 'Original game'
        self.output = self.root / 'Hybrid game'

    def test_plan_follows_required_dependencies(self):
        self.assertEqual([], plan('merge', 'game.local', [])['modules'])
        self.assertEqual(['account', 'iap'], plan('counter', 'game.test', ['iap'])['modules'])
        self.assertEqual(['ads', 'economy'], plan('idle', 'game.local', [])['modules'])
        self.assertEqual(['account', 'ads', 'cloud'], plan('runner', 'game.local', ['cloud'])['modules'])
        for value in ('../outside', 'game', 'My Game', 'game.n\n', 'game.'):
            with self.assertRaises(ValueError):
                plan('blank', value, [])

    def test_optional_wheel_is_explicit_and_preserves_shop(self):
        with self.assertRaises(ValueError):
            plan('merge', 'game.wheel', ['wheel'])
        generate(self.source, plan('levels', 'game.wheel', ['wheel']))
        presenter = (self.source / 'Assets/Game/Features/Home/Scripts/HomePresenter.cs').read_text()
        tools = self.source / 'Sources/ConfigSource/Luban/Tools'
        self.assertTrue((tools / 'Luban.dll').is_file())
        self.assertTrue((tools / 'sha256.json').is_file())
        script = self.source / 'Sources/ConfigSource/export_configs.py'
        result = subprocess.run([sys.executable, '-B', str(script), '--check'], cwd=self.source,
                                capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stderr + result.stdout)
        self.assertIn('OpenShopAsync', presenter)
        self.assertIn('OpenSpinWheelAsync', presenter)
        self.assertTrue((self.source / 'Assets/Game/Editor/CookbookPrefab.cs').is_file())

    def test_never_overwrite_or_nest(self):
        self.source.mkdir()
        with self.assertRaises(ValueError):
            generate(self.source, self.profile)
        (self.source / 'ProjectSettings').mkdir()
        (self.source / 'ProjectSettings/ProjectVersion.txt').touch()
        with self.assertRaises(ValueError):
            generate(self.source / 'nested', self.profile)
        self.assertFalse((self.source / 'nested').exists())

    def test_new_games_are_independent_and_launch_the_selected_game(self):
        salts = []
        for folder in (self.source, self.output):
            generate(folder, self.profile)
            settings = (folder / 'Assets/Settings/FrameworkSettings_App.asset').read_text()
            salts.append(re.search('integritySalt: ([a-f0-9]{64})', settings).group(1))
            self.assertIn('gameId: com.example.orchard', settings)
            self.assertTrue((folder / 'Assets/Game/Scenes/Boot.unity').is_file())
            self.assertFalse((folder / 'Assets/Game/Features/Home').exists())
            self.assertFalse((folder / 'Assets/Game/Bootstrap/DevelopmentStoreInstaller.cs').exists())
            self.assertIn('SwitchToWeChatMiniGame', (folder / 'Assets/Editor/Platforms/ApplyTarget.cs').read_text())
            self.assertNotIn('#if UNITY_EDITOR', (folder / 'Assets/Game/Features/Samples/Scripts/MergeBoard.cs').read_text())
            self.assertEqual(self.profile, json.loads((folder / 'game-profile.json').read_text()))
        self.assertNotEqual(*salts)

    def test_upgrade_preserves_identity_and_custom_game_files(self):
        generate(self.source, self.profile)
        game = 'Assets/Game/Features/Samples/Scripts/MergeBoard.cs'
        with (self.source / game).open('a') as f:
            f.write('// customization\n')
        preview = upgrade(self.source, cloud=True)
        self.assertTrue(preview['preview'])
        self.assertFalse(self.output.exists())
        applied = upgrade(self.source, self.output, cloud=True)
        self.assertEqual(preview['changes'], applied['changes'])
        for name in (game, game + '.meta', 'Assets/Game/Scenes/Boot.unity', 'Assets/Settings/FrameworkSettings_App.asset',
                     'Assets/Settings/FrameworkSettings_MiniGame.asset'):
            self.assertEqual((self.output / name).read_bytes(), (self.source / name).read_bytes())
        self.assertEqual(self.profile, json.loads((self.source / 'game-profile.json').read_text()))
        self.assertEqual(['account', 'ads', 'cloud', 'iap'], applied['profile']['modules'])
        self.assertEqual(applied['profile'], json.loads((self.output / 'game-profile.json').read_text()))
        with self.assertRaises(ValueError):
            upgrade(self.output, cloud=True)

    def test_upgrade_refuses_custom_boot_and_locked_sources(self):
        generate(self.source, self.profile)
        (self.source / 'Temp').mkdir()
        (self.source / 'Temp/UnityLockfile').touch()
        with self.assertRaisesRegex(ValueError, 'Close'):
            upgrade(self.source, self.output)
        generate(self.output, self.profile)
        (self.output / 'Assets/Game/Bootstrap/GameLifetimeScope.cs').write_text('// custom')
        with self.assertRaisesRegex(ValueError, 'manual merge'):
            upgrade(self.output, self.root / 'New')
        self.assertFalse((self.root / 'New').exists())
