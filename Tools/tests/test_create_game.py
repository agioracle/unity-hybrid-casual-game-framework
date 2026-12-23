import json
from pathlib import Path
import re
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from creation.generator import generate, project_plan
from upgrade_game import upgrade


class GameCreationTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.profile = project_plan('com.example.puzzle', ['economy', 'ads'], 'WeChat')
        self.source = self.root / 'Original game'
        self.output = self.root / 'Hybrid game'

    def test_incomplete_profile_never_creates_a_project(self):
        with self.assertRaisesRegex(ValueError, 'Create Game profile'):
            generate(self.source, {})
        self.assertFalse(self.source.exists())

    def test_unknown_profile_is_rejected_before_upgrade(self):
        self.source.mkdir()
        marker = self.source / 'game-profile.json'
        marker.write_text('{}')
        with self.assertRaisesRegex(ValueError, 'Create Game profile'):
            upgrade(self.source, self.output)
        self.assertEqual('{}', marker.read_text())
        self.assertFalse(self.output.exists())

    def test_never_overwrite_or_nest(self):
        self.source.mkdir()
        with self.assertRaises(ValueError):
            generate(self.source, self.profile)
        (self.source / 'ProjectSettings').mkdir()
        (self.source / 'ProjectSettings/ProjectVersion.txt').touch()
        with self.assertRaises(ValueError):
            generate(self.source / 'nested', self.profile)
        self.assertFalse((self.source / 'nested').exists())

    def test_starter_preserves_reflection_only_presenter_constructor(self):
        generate(self.source, self.profile)
        game = self.source / 'Assets/Game'
        self.assertIn('RegisterWindow<StartupPresenter>', (game / 'Bootstrap/GameLifetimeScope.cs').read_text())
        view = (game / 'Features/Startup/Scripts/StartupView.cs').read_text()
        self.assertRegex(view, r'\[UnityEngine\.Scripting\.Preserve\]\s+public StartupPresenter\(\)')

    def test_no_config_preserves_injected_startup_message(self):
        generate(self.source, project_plan('com.test.startup', config='none'))
        message = (self.source / 'Assets/Game/Bootstrap/StartupMessage.cs').read_text()
        self.assertRegex(message, r'\[UnityEngine\.Scripting\.Preserve\]\s+public StartupMessage\(\)')

    def test_new_games_are_independent_and_launch_the_selected_game(self):
        salts = []
        for folder in (self.source, self.output):
            generate(folder, self.profile)
            settings = (folder / 'Assets/Settings/FrameworkSettings_App.asset').read_text()
            salts.append(re.search('integritySalt: ([a-f0-9]{64})', settings).group(1))
            self.assertIn('gameId: com.example.puzzle', settings)
            self.assertTrue((folder / 'Assets/Game/Scenes/Boot.unity').is_file())
            self.assertFalse((folder / 'Assets/Game/Features/Home').exists())
            self.assertFalse((folder / 'Assets/Game/Bootstrap/DevelopmentStoreInstaller.cs').exists())
            self.assertIn('SwitchToWeChatMiniGame', (folder / 'Assets/Editor/Platforms/ApplyTarget.cs').read_text())
            self.assertTrue((folder / 'Assets/Game/Features/Startup/Scripts/StartupView.cs').is_file())
            self.assertEqual(self.profile, json.loads((folder / 'game-profile.json').read_text()))
        self.assertNotEqual(*salts)

    def test_upgrade_preserves_identity_and_custom_game_files(self):
        generate(self.source, self.profile)
        game = 'Assets/Game/Features/Startup/Scripts/StartupView.cs'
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
        self.assertTrue({'account', 'ads', 'cloud', 'iap', 'economy'}.issubset(applied['profile']['resolvedModules']))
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
        (self.output / 'Assets/Game/Bootstrap/SelectionInstaller.cs').write_text('// custom')
        with self.assertRaisesRegex(ValueError, 'manual merge'):
            upgrade(self.output, self.root / 'New')
        self.assertFalse((self.root / 'New').exists())
