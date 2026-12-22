"""Exercise incremental installation using disposable games only."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common import project_files
from creation.generator import generate, project_plan, ROOT
from manage_modules import manage, PENDING, PROFILE, KITS
from sync_profiles import SHARED, sync_all
from upgrade_game import upgrade


class ManageModulesTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.game = Path(tmp.name).resolve() / 'Puzzle Studio'

    def create(self, *modules, config='json'):
        generate(self.game, project_plan('game.test', modules, 'Shared', config))

    def apply(self, *modules):
        result = manage(self.game, list(modules))
        applied = manage(self.game, list(modules), result['token'])
        self.assertTrue((Path(applied['backup']) / 'files/committed.json').is_file())
        return result

    def snapshot(self):
        return project_files.inventory(self.game, SHARED)

    def test_offline_editor_and_cli_then_sync(self):
        self.game.mkdir()
        for rel in SHARED:
            src = ROOT / rel
            if src.is_dir():
                shutil.copytree(src, self.game / rel, ignore=shutil.ignore_patterns('__pycache__'))
            elif src.is_file():
                shutil.copy2(src, self.game / rel)
        subprocess.check_output([sys.executable, 'Tools/create_game.py', '--id', 'game.offline',
                                 '--config', 'none'], cwd=self.game)
        self.assertFalse((self.game / KITS).exists())
        self.assertTrue((self.game / 'Assets/Editor/ManageModulesWindow.cs').exists())
        cmd = [sys.executable, 'Tools/manage_modules.py', '--add', 'ads', '--add', 'quests']
        before = self.snapshot()
        report = json.loads(subprocess.check_output(cmd, cwd=self.game))
        self.assertEqual(before, self.snapshot())
        self.assertEqual(['ads', 'quests'], report['added'])
        subprocess.check_output(cmd + ['--apply', report['token']], cwd=self.game)
        cached = self.game / 'Tools/creation/offline' / KITS / 'Economy.meta'
        cached.write_text('modified')
        rejected = subprocess.run(cmd[:2] + ['--add', 'economy'], cwd=self.game, capture_output=True, text=True)
        self.assertNotEqual(0, rejected.returncode)
        self.assertIn('Modified kit source', rejected.stderr)
        self.assertFalse((self.game / 'Assets/Game/Data').exists())
        installer = (self.game / 'Assets/Game/Bootstrap/SelectionInstaller.cs').read_text()
        self.assertIn('EnableAds = true', installer)
        self.assertNotIn('RemoteConfig', installer)
        self.assertIn('QuestInstaller', installer)
        self.assertNotIn('CheckInInstaller', installer)
        self.assertTrue(sync_all(self.game, ['Android'])['succeeded'])
        target = self.game / 'TargetPlatforms/Puzzle Studio_Android'
        self.assertTrue((target / KITS / 'LiveOps').exists())
        self.assertFalse((target / 'Tools/creation').exists())
        self.assertFalse((target / 'Tools/manage_modules.py').exists())
        with self.assertRaisesRegex(ValueError, 'main game'):
            manage(target, ['audio'])

    def test_preserve_business_settings_tables_and_custom_references(self):
        self.create('checkin')
        for rel in ('Assets/Game/Bootstrap/GameEntry.cs', 'Assets/Game/Bootstrap/GameLifetimeScope.cs',
                    'Assets/Settings/FrameworkSettings_App.asset', 'Sources/ConfigSource/JSON/settings.json'):
            with (self.game / rel).open('a') as stream:
                stream.write('\n  \n')
        asm = self.game / 'Assets/Game/Features/Game.Features.asmdef'
        spec = json.loads(asm.read_bytes())
        spec['references'].append('Custom.Contracts')
        spec['defineConstraints'] = ['GAME_RULES']
        asm.write_text(json.dumps(spec))
        before = self.snapshot()
        result = self.apply('quests')
        self.assertIn(KITS + '/LiveOps/Quests/Quests.cs', result['created'])
        self.assertEqual(sorted([PROFILE, 'Assets/Game/Bootstrap/SelectionInstaller.cs',
                                 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs']), result['updated'])
        self.apply('economy')
        after = self.snapshot()
        for name, digest in before.items():
            if name not in result['updated'] and not name.endswith('.asmdef'):
                self.assertEqual(digest, after[name], name)
        updated = json.loads(asm.read_bytes())
        self.assertEqual(['GAME_RULES'], updated['defineConstraints'])
        self.assertTrue({'Custom.Contracts', 'HCGF.Template.Economy', 'HCGF.Rewind', 'HCGF.UtilityAI'}
                        <= set(updated['references']))

    def test_incremental_ads_supports_existing_hybrid_upgrade(self):
        self.create()
        self.apply('ads')
        target = self.game.parent / 'Hybrid'
        before = self.snapshot()
        upgrade(self.game, target, cloud=True)
        self.assertEqual(before, self.snapshot())
        profile = json.loads((target / PROFILE).read_bytes())
        self.assertEqual(project_plan('game.test', ['ads', 'iap', 'cloud', 'entitlements'], 'Shared'), profile)

    def test_custom_guard_does_not_silently_admit_new_simulations(self):
        self.create('ads')
        guard = self.game / 'Assets/Editor/Validation/DevelopmentAdapterGuard.cs'
        guard.write_text('// custom production provider')
        before = self.snapshot()
        with self.assertRaisesRegex(ValueError, 'development build guard'):
            manage(self.game, ['iap'])
        self.assertEqual(before, self.snapshot())
        self.apply('quests')
        self.assertEqual('// custom production provider', guard.read_text())

    def test_nested_kit_and_development_installers(self):
        self.create('iap', 'entitlements')
        nested = self.game / KITS / 'Monetization/Entitlements/MonetizationModel.cs'
        nested.write_text(nested.read_text() + '// game-specific\n')
        original = nested.read_bytes()
        self.apply('ads')
        self.assertEqual(original, nested.read_bytes())
        self.apply('cloud')
        self.assertEqual(project_plan('game.test', ['iap', 'entitlements', 'ads', 'cloud'], 'Shared'),
                         json.loads((self.game / PROFILE).read_bytes()))
        installer = self.game / 'Assets/Game/Bootstrap/DevelopmentAccountInstaller.cs'
        self.assertIn('new CloudSaveInstaller', installer.read_text())

    def test_add_remote_to_offline_ads_without_creating_tables(self):
        self.create('ads', config='none')
        report = self.apply('remote')
        self.assertEqual(['remote'], report['added'])
        self.assertEqual([], report['dependencies'])
        self.assertFalse((self.game / 'Assets/Game/Data').exists())
        self.assertFalse((self.game / 'Sources/ConfigSource').exists())
        for asm in ('Bootstrap/Game.Bootstrap', 'Features/Game.Features', 'Tests/PlayMode/Game.Tests.PlayMode'):
            spec = json.loads((self.game / 'Assets/Game' / (asm + '.asmdef')).read_bytes())
            self.assertEqual(1, spec['references'].count('HCGF.Config'))
        code = (self.game / 'Assets/Game/Bootstrap/SelectionInstaller.cs').read_text()
        self.assertEqual(1, code.count('RemoteConfigInstaller'))
        self.assertNotIn('LocalConfigInstaller', code)
        with self.assertRaisesRegex(ValueError, 'not installed'):
            manage(self.game, ['remote'])

    def test_version_mismatch_stops_before_writing(self):
        self.create('iap')
        profile = json.loads((self.game / PROFILE).read_bytes())
        profile['generatorVersion'] = '2.2'
        (self.game / PROFILE).write_text(json.dumps(profile))
        before = self.snapshot()
        with self.assertRaisesRegex(ValueError, 'current Create Game profile'):
            manage(self.game, ['ads'])
        self.assertEqual(before, self.snapshot())

    def test_preview_only_explains_new_implicit_modules(self):
        self.create('ads')
        report = self.apply('iap', 'cloud')
        self.assertEqual(['Account\n    Required by Cloud save, In-app purchases'], report['dependencies'])
        self.assertEqual([], manage(self.game, ['quests'])['dependencies'])
        self.assertEqual(project_plan('game.test', ['ads', 'iap', 'cloud'], 'Shared'),
                         json.loads((self.game / PROFILE).read_bytes()))

    def test_debug_is_optional_and_can_be_added_after_store_and_cloud(self):
        self.create('iap', 'cloud', config='none')
        scripts = self.game / 'Assets/Game/Bootstrap'
        account = scripts / 'DevelopmentAccountInstaller.cs'
        store = scripts / 'DevelopmentStoreInstaller.cs'
        self.assertFalse((self.game / KITS / 'Debug').exists())
        for path in (account, store):
            self.assertNotIn('Debug', path.read_text())
        self.assertIn('await RunAsync(null, ct)', store.read_text())
        self.assertIn('await _accounts.LoginAsync(ct)', account.read_text())
        self.apply('debug')
        self.assertIn('Sync test progress', account.read_text())
        self.assertIn('Restore test orders', store.read_text())
        with self.assertRaisesRegex(ValueError, 'not installed'):
            manage(self.game, ['audio'])

    def test_external_cli_and_missing_registration(self):
        self.create()
        cmd = [sys.executable, str(ROOT / 'Tools/manage_modules.py'), '--project', str(self.game), '--add', 'toast']
        report = json.loads(subprocess.check_output(cmd))
        subprocess.check_output(cmd + ['--apply', report['token']])
        profile = json.loads((self.game / PROFILE).read_bytes())
        self.assertIn('toast', profile['resolvedModules'])
        self.assertNotIn('flying', profile['resolvedModules'])
        scope = self.game / 'Assets/Game/Bootstrap/GameLifetimeScope.cs'
        scope.write_text(scope.read_text().replace('InstallSelection(builder);', '// custom'))
        with self.assertRaisesRegex(ValueError, 'InstallSelection'):
            manage(self.game, ['checkin'])

    def test_unrecognized_or_already_installed(self):
        self.create('checkin')
        before = self.snapshot()
        for ids in ([], ['checkin'], ['core'], ['config'], ['bad'], ['-checkin']):
            with self.assertRaises(ValueError):
                manage(self.game, ids)
        self.assertEqual(before, self.snapshot())
        profile = json.loads((self.game / PROFILE).read_bytes())
        profile['resolvedModules'].remove('checkin')
        (self.game / PROFILE).write_text(json.dumps(profile))
        with self.assertRaisesRegex(ValueError, 'Profile differs'):
            manage(self.game, ['quests'])

    def test_incremental_independent_services_preserve_sources(self):
        self.create('localization', 'toast', 'quests', 'iap')
        root = self.game / 'Assets/Game/Bootstrap'
        account = root / 'DevelopmentAccountInstaller.cs'
        store = root / 'DevelopmentStoreInstaller.cs'
        self.assertNotIn('ICloudSaveTransport', account.read_text())
        self.assertNotIn('PushAsync', account.read_text())
        self.assertNotIn('remove_ads', store.read_text())
        self.assertIn('test_credit', store.read_text())
        self.assertFalse((self.game / KITS / 'Monetization').exists())
        self.assertFalse((self.game / KITS / 'LiveOps/CheckIn').exists())
        self.assertNotIn('TableInstaller', (root / 'SelectionInstaller.cs').read_text())
        sources = ['Sources', 'Assets/Game/Core', 'Assets/Game/Data']
        before = project_files.inventory(self.game, sources)
        added = self.apply('tables', 'flying', 'checkin', 'entitlements', 'cloud')
        self.assertEqual([], added['dependencies'])
        self.assertEqual(before, project_files.inventory(self.game, sources))
        self.assertTrue((self.game / KITS / 'LiveOps/CheckIn/CheckIn.cs').exists())
        self.assertIn('ICloudSaveTransport', account.read_text())
        self.assertIn('remove_ads', store.read_text())
        self.assertIn('test_credit', store.read_text())
        for installer in ['TableInstaller', 'LocalizationInstaller', 'ToastInstaller', 'FlyingRewardInstaller']:
            self.assertEqual(1, (root / 'SelectionInstaller.cs').read_text().count(installer))

    def test_stale_preview_and_custom_script(self):
        self.create()
        token = manage(self.game, ['quests'])['token']
        asm = self.game / 'Assets/Game/Bootstrap/Game.Bootstrap.asmdef'
        asm.write_text(asm.read_text() + '\n')
        before = self.snapshot()
        with self.assertRaisesRegex(ValueError, 'Preview again'):
            manage(self.game, ['quests'], token)
        self.assertEqual(before, self.snapshot())
        for rel in ('Tests/PlayMode/StarterPlayTests.cs', 'Bootstrap/SelectionInstaller.cs'):
            custom = self.game / 'Assets/Game' / rel
            custom.write_text('// game code')
            with self.assertRaisesRegex(ValueError, 'manual merge'):
                manage(self.game, ['quests'], token)
            self.assertEqual('// game code', custom.read_text())

    def test_file_and_guid_collisions(self):
        self.create()
        conflicting = self.game / KITS / 'LiveOps.meta'
        conflicting.parent.mkdir(parents=True)
        conflicting.write_text('custom')
        with self.assertRaisesRegex(ValueError, 'collision'):
            manage(self.game, ['quests'])
        conflicting.unlink()
        shutil.copy2(ROOT / KITS / 'LiveOps.meta', self.game / 'Assets/Game/Existing.meta')
        with self.assertRaisesRegex(ValueError, 'GUID collision'):
            manage(self.game, ['quests'])

    def test_failed_commit_and_interrupted_recovery(self):
        self.create()
        before = self.snapshot()
        token = manage(self.game, ['quests'])['token']
        copy = project_files.atomic_copy

        def fail(src, dst):
            if dst == self.game / PROFILE:
                raise OSError('simulated disk failure')
            copy(src, dst)

        with patch.object(project_files, 'atomic_copy', fail), self.assertRaises(OSError):
            manage(self.game, ['quests'], token)
        self.assertEqual(before, self.snapshot())
        with patch.object(project_files, 'atomic_copy', fail), patch.object(project_files, 'restore'), self.assertRaises(OSError):
            manage(self.game, ['quests'], token)
        self.assertTrue((self.game / PENDING / 'files/journal.json').exists())
        with self.assertRaisesRegex(ValueError, 'pending'):
            manage(self.game, ['audio'])
        with self.assertRaisesRegex(ValueError, 'incomplete'):
            sync_all(self.game)
        manage(self.game, [], recover=True)
        self.assertFalse((self.game / KITS).exists())
        self.assertEqual(before, self.snapshot())
