import importlib.util
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common import project_files
from creation.game_plan import ROOT, TARGETS
from sync_profiles import SHARED, sync, sync_all
from upgrade_game import compatibility, upgrade


class ProfileWorkflowTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve() / 'Puzzle Studio'
        self.root.mkdir()
        self.profiles = self.root / 'TargetPlatforms'
        for name in SHARED:
            f = ROOT / name
            if f.is_dir():
                shutil.copytree(f, self.root / name, ignore=shutil.ignore_patterns('__pycache__', '.DS_Store'))
            elif f.is_file():
                shutil.copy2(f, self.root / name)

    def initialize(self, *args, ok=True):
        result = subprocess.run([sys.executable, 'Tools/create_game.py', '--id', 'com.test.puzzle', *args],
                                cwd=self.root, capture_output=True, text=True)
        self.assertEqual(ok, result.returncode == 0, result.stderr)
        return result

    def test_moved_scope_preserves_custom_references_and_redirects_only_stock_preset(self):
        self.initialize('--config', 'none')
        game = self.root / 'Assets/Game'
        for suffix in ('cs', 'cs.meta'):
            name = 'GameLifetimeScope.' + suffix
            (game / 'Bootstrap' / name).rename(game / name)
        scene = game / 'Scenes/Boot.unity'
        original = scene.read_text()
        def preset(name):
            return (self.root / f'Assets/Settings/FrameworkSettings_{name}.asset.meta').read_text().splitlines()[1]
        app, mini = preset('App'), preset('MiniGame')
        target = Path(sync('WeChat', self.root)['output']) / 'Assets/Game/Scenes/Boot.unity'
        self.assertEqual(original.replace(app, mini), target.read_text())
        custom = original.replace(app, 'guid: ' + 'a' * 32)
        scene.write_text(custom)
        sync('WeChat', self.root)
        self.assertEqual(custom, target.read_text())

    def test_platform_override_per_target_reversible_and_transactional(self):
        self.initialize('--config', 'none')
        scene = Path('Assets/Game/Scenes/Boot.unity')
        stock = (self.root / scene).read_text()
        # Unity writes the empty serialized reference when saving an existing scene.
        (self.root / scene).write_text(stock.replace('  settings: {', '  platformOverride: {fileID: 0}\n  settings: {'))
        folder = self.root / 'Assets/Settings/Platforms'
        folder.mkdir()
        script = self.root / 'Packages/com.hcgf.framework/Runtime/Bootstrap/Preset/PlatformSettingsOverride.cs.meta'
        script_guid = script.read_text().splitlines()[1]
        targets = ('Android', 'iOS', 'WeChat', 'Douyin')
        for index, target in enumerate(targets, 1):
            (folder / (target + '.asset')).write_text('  m_Script: {fileID: 11500000, ' + script_guid + ', type: 3}\n')
            (folder / (target + '.asset.meta')).write_text('guid: ' + str(index) * 32 + '\n')
        for index, target in enumerate(targets, 1):
            copy = Path(sync(target, self.root)['output'])
            text = (copy / scene).read_text()
            self.assertEqual(1, text.count('  platformOverride:'))
            self.assertIn('platformOverride: {fileID: 11400000, guid: ' + str(index) * 32, text)
            suffix = 'App' if index <= 2 else 'MiniGame'
            preset = Path(f'Assets/Settings/FrameworkSettings_{suffix}.asset')
            self.assertIn((self.root / (str(preset) + '.meta')).read_text().splitlines()[1], text)
            self.assertEqual((copy / preset).read_bytes(), (self.root / preset).read_bytes())
            self.assertEqual(0, sync(target, self.root)['updated'])
        self.assertIn('platformOverride: {fileID: 0}', (self.root / scene).read_text())
        (folder / 'Douyin.asset').write_text('not an override')
        with self.assertRaisesRegex(ValueError, 'Invalid PlatformSettingsOverride'):
            sync('Douyin', self.root)
        self.assertEqual(text, (copy / scene).read_text())
        for name in ('Douyin.asset', 'Douyin.asset.meta'):
            (folder / name).unlink()
        sync('Douyin', self.root)
        self.assertIn('platformOverride: {fileID: 0}', (copy / scene).read_text())

    def test_editor_roundtrip(self):
        payload = dict(name='项目 A', id='game.test', targets=[], config='json', modules=['quests'])

        def invoke(*args, ok=True):
            proc = subprocess.run([sys.executable, 'Tools/create_game.py', '--editor', *args],
                                  cwd=self.root, env=dict(os.environ, HCGF_REQUEST=json.dumps(payload)),
                                  capture_output=True, text=True)
            self.assertEqual(ok, proc.returncode == 0, proc.stderr)
            if ok:
                return json.loads(proc.stdout)

        settings = self.root / 'ProjectSettings/ProjectSettings.asset'
        before = settings.read_bytes()
        plan = invoke('--resolve')
        preview = invoke('--preview')
        self.assertEqual([], plan['dependencies'])
        self.assertEqual(plan['dependencies'], preview['dependencies'])
        payload['token'] = 'stale'
        invoke(ok=False)
        self.assertFalse((self.root / 'game-profile.json').exists())
        payload['token'] = preview['token']
        template = self.root / 'Tools/creation/templates/Game/Bootstrap/GameEntry.cs'
        template.write_text(template.read_text() + '// template change')
        invoke(ok=False)
        self.assertFalse((self.root / 'Assets/Game/Bootstrap').exists())
        payload['token'] = invoke('--preview')['token']
        self.assertEqual(plan, invoke())
        self.assertIn('// template change', (self.root / 'Assets/Game/Bootstrap/GameEntry.cs').read_text())
        self.assertEqual('项目 A', json.loads((self.root / 'game-profile.json').read_text())['displayName'])
        self.assertEqual(before, settings.read_bytes())  # Unity owns PlayerSettings in editor mode.

    def test_no_target_until_first_switch_and_no_repeat_initialization(self):
        user = self.root / 'Assets/Game/Features/UserNotes.txt'
        user.parent.mkdir()
        user.write_text('keep me')
        self.initialize('--preview', '--module', 'quests')
        self.assertFalse((self.root / 'game-profile.json').exists())
        self.initialize('--module', 'quests')
        self.assertFalse(self.profiles.exists())
        self.assertEqual('keep me', user.read_text())
        profile = json.loads((self.root / 'game-profile.json').read_text())
        self.assertEqual('Shared', profile['platform'])
        self.assertEqual(self.root.name, profile['displayName'])
        self.assertFalse((self.root / 'Assets/Editor/Platforms/ApplyTarget.cs').exists())
        self.assertFalse((self.root / 'Assets/Template/Modules/Economy').exists())
        self.assertTrue((self.root / 'Assets/Template/Modules/LiveOps').exists())
        before = project_files.inventory(self.root, SHARED)
        self.assertIn('Already initialized', self.initialize(ok=False).stderr)
        self.assertEqual(before, project_files.inventory(self.root, SHARED))
        for i, target in enumerate(TARGETS, 1):
            result = sync(target, self.root)
            self.assertEqual('Created', result['action'])
            self.assertEqual(i, len([f for f in self.profiles.iterdir() if not f.name.startswith('.')]))
            self.assertEqual(0, sync(target, self.root)['updated'])
            self.assertEqual(profile, json.loads((self.profiles / (self.root.name + "_" + target) / 'game-profile.json').read_text()))

    def test_sync_excludes_framework_maintenance_but_keeps_game_tools(self):
        self.initialize()
        custom = 'Tools/verify_my_game.py'
        (self.root / custom).write_text('# project check')
        target = Path(sync('Android', self.root)['output'])
        self.assertEqual('# project check', (target / custom).read_text())
        for path in ('tests', 'reference_backend', 'creation', 'verification', 'common', 'create_game.py', 'sync_profiles.py', 'upgrade_game.py'):
            self.assertFalse((target / 'Tools' / path).exists())
            self.assertTrue((self.root / 'Tools' / path).exists())
        self.assertEqual(0, sync('Android', self.root)['updated'])

    def test_four_platform_profiles_survive_shared_settings_changes(self):
        self.initialize('--name', '星球 Orbit_15', *(arg for t in TARGETS for arg in ('--platform', t)))
        settings = 'ProjectSettings/ProjectSettings.asset'
        main = self.root / settings
        shared = main.read_text().replace('scriptingDefineSymbols: {}',
            'scriptingDefineSymbols:\n    Standalone: DESKTOP\n    WebGL: SHARED;HCGF_DOUYIN_MINIGAME;HCGF_WECHAT_SDK_INSTALLED')
        shared = shared.replace('iOSTargetOSVersionString: 12.0', 'iOSTargetOSVersionString: 16.2')
        shared = shared.replace('companyName: DefaultCompany', 'companyName: Studio')
        main.write_text(shared)
        for t in TARGETS:
            q = self.profiles / ('星球 Orbit_15_' + t)
            file = q / settings
            collector = 'Assets/AssetBundleCollectorSetting.asset'
            for name in (collector, collector + '.meta'):
                self.assertEqual((self.root / name).read_bytes(), (q / name).read_bytes())
            if t == 'WeChat':
                file.write_text(file.read_text().replace('HCGF_WECHAT_MINIGAME',
                    'HCGF_WECHAT_MINIGAME;HCGF_WECHAT_SDK_INSTALLED'))
            sync(t, self.root)
            text = file.read_text()
            self.assertIn('companyName: Studio', text)
            self.assertIn('Standalone: DESKTOP', text)
            if t == 'Android':
                self.assertIn('AndroidTargetArchitectures: 2', text)
                self.assertIn('scriptingBackend:\n    Android: 1', text)
                self.assertIn('managedStrippingLevel:\n    Android: 2', text)
            elif t == 'iOS':
                self.assertIn('iOSTargetOSVersionString: 16.2', text)
                self.assertIn('managedStrippingLevel:\n    iPhone: 2', text)
            else:
                expected = 'SHARED;HCGF_' + t.upper() + '_MINIGAME'
                if t == 'WeChat':
                    expected += ';HCGF_WECHAT_SDK_INSTALLED'
                self.assertIn('WebGL: ' + expected + '\n', text)
                for line in ('managedStrippingLevel:\n    WebGL: 3', 'webGLMemorySize: 256',
                             'webGLCompressionFormat: 2', 'webGLThreadsSupport: 0',
                             'webGLDataCaching: 0', 'webGLExceptionSupport: 1', 'stripEngineCode: 1'):
                    self.assertIn(line, text)
            self.assertEqual(0, sync(t, self.root)['updated'])
        self.assertEqual(shared, main.read_text())

    def test_android_editor_empty_icons_and_managed_collector_conflicts(self):
        self.initialize()
        q = Path(sync('Android', self.root)['output'])
        settings = 'ProjectSettings/ProjectSettings.asset'
        file = q / settings
        icons = ('  - m_BuildTarget: Android\n    m_Icons:\n    - m_Textures: []\n'
                 '      m_Width: 432\n      m_Height: 432\n      m_Kind: 2\n      m_SubKind: \n')
        anchor = '  m_BuildTargetBatching:'
        file.write_text(file.read_text().replace(anchor, icons + anchor))
        self.assertEqual(0, sync('Android', self.root)['updated'])
        self.assertIn(icons, file.read_text())
        main = self.root / settings
        main.write_text(main.read_text().replace(anchor, icons.replace('432', '192') + anchor))
        self.assertEqual(1, sync('Android', self.root)['updated'])
        self.assertNotIn(icons, file.read_text())
        self.assertIn(icons.replace('432', '192'), file.read_text())
        asset = 'Assets/AssetBundleCollectorSetting.asset'
        src, dst = self.root / asset, q / asset
        src.write_text(src.read_text().replace('ShowPackageView: 0', 'ShowPackageView: 1'))
        self.assertEqual(1, sync('Android', self.root)['updated'])
        self.assertEqual(src.read_bytes(), dst.read_bytes())
        dst.write_text(dst.read_text().replace('UniqueBundleName: 0', 'UniqueBundleName: 1'))
        customized = dst.read_bytes()
        with self.assertRaisesRegex(ValueError, 'collector conflicts'):
            sync('Android', self.root)
        self.assertEqual(customized, dst.read_bytes())

    def test_legacy_collectors_keep_guids_and_customizations_fail_closed(self):
        self.initialize()
        asset = 'Assets/AssetBundleCollectorSetting.asset'
        meta = asset + '.meta'
        original = (self.root / asset).read_text()
        importer = (self.root / meta).read_text()
        for name in (asset, meta):
            (self.root / name).unlink()
        q = Path(sync('WeChat', self.root)['output'])
        for folder, guid in ((self.root, '1'), (q, '2')):
            (folder / asset).write_text(original.replace('m_EditorClassIdentifier:', 'm_EditorClassIdentifier: '))
            (folder / meta).write_text(re.sub('guid: [0-9a-f]+', 'guid: ' + guid * 32, importer))
        local = (q / meta).read_bytes()
        (self.root / 'Sources/change.txt').write_text('changed')
        self.assertEqual(1, sync('WeChat', self.root)['updated'])
        self.assertEqual(0, sync('WeChat', self.root)['updated'])
        self.assertEqual(local, (q / meta).read_bytes())
        for folder in (self.root, q):
            for name, extra in ((asset, '  Custom: 1\n'), (meta, '  custom: 1\n')):
                f = folder / name
                before = f.read_bytes()
                f.write_bytes(before + extra.encode())
                with self.assertRaisesRegex(ValueError, 'conflicts'):
                    sync('WeChat', self.root)
                self.assertEqual(before + extra.encode(), f.read_bytes())
                f.write_bytes(before)

    def test_game_name_and_legacy_migration(self):
        self.initialize('--name', '项目 A_B', '--platform', 'Douyin')
        project = self.profiles / '项目 A_B_Douyin'
        self.assertTrue((project / '.hcgf-profile.json').is_file())
        self.assertFalse((self.root / 'IsolatedProjects').exists())
        legacy = self.root / 'IsolatedProjects/Profiles/Douyin'
        legacy.parent.mkdir(parents=True)
        project.rename(legacy)
        local = 'Assets/Editor/StarkBuilderSetting.asset'
        (legacy / local).write_text('local')
        lock = legacy / 'Temp/UnityLockfile'
        lock.parent.mkdir()
        lock.touch()
        self.assertFalse(sync_all(self.root)['succeeded'])
        self.assertFalse(project.exists())
        lock.unlink()
        project.mkdir()
        with self.assertRaisesRegex(ValueError, 'Both old and new'):
            sync('Douyin', self.root)
        project.rmdir()
        pending = legacy.parent / '.Douyin-sync'
        pending.mkdir()
        with self.assertRaisesRegex(ValueError, 'Sync pending'):
            sync('Douyin', self.root)
        sync('Douyin', self.root, recover=True)
        (self.root / 'game-platforms.json').unlink()
        report = sync_all(self.root)
        self.assertTrue(report['succeeded'], report)
        self.assertEqual(str(project), report['results'][0]['output'])
        self.assertFalse(legacy.exists())
        self.assertEqual('local', (project / local).read_text())
        self.assertEqual(0, sync('Douyin', self.root)['updated'])

    def test_multiselect_and_partial_failure_recovery(self):
        self.initialize('--platform', 'Android', '--platform', 'WeChat', '--platform', 'WeChat')
        self.assertEqual({'Puzzle Studio_Android', 'Puzzle Studio_WeChat'}, {f.name for f in self.profiles.iterdir()})
        lock = self.profiles / 'Puzzle Studio_Android/Temp/UnityLockfile'
        lock.parent.mkdir()
        lock.touch()
        (self.root / 'Sources/multi.txt').write_text('updated')
        result = sync_all(self.root, ['iOS'])
        self.assertFalse(result['succeeded'])
        self.assertEqual(['Failed', 'Created', 'Synchronized'], [row['action'] for row in result['results']])
        self.assertFalse((self.profiles / 'Puzzle Studio_Android/Sources/multi.txt').exists())
        self.assertFalse((self.profiles / 'Puzzle Studio_Douyin').exists())
        for target in ['WeChat', 'iOS']:
            self.assertEqual('updated', (self.profiles / (self.root.name + "_" + target) / 'Sources/multi.txt').read_text())
        lock.unlink()
        self.assertTrue(sync_all(self.root)['succeeded'])
        self.assertTrue((self.profiles / 'Puzzle Studio_Android/Sources/multi.txt').exists())

    def test_refresh_reconciles_all_files_and_preserves_local_sdk(self):
        self.initialize('--config', 'none')
        self.assertFalse((self.root / 'Assets/Game/Data').exists())
        self.assertFalse((self.root / 'Assets/Editor/Config').exists())
        self.assertFalse((self.root / 'Assets/Game/Editor').exists())
        self.assertFalse((self.root / 'Assets/Editor/Creation').exists())
        self.assertFalse((self.root / 'Sources/ConfigSource/JSON').exists())
        old = 'Assets/Game/Features/Old.txt'
        (self.root / old).write_text('before')
        copy = Path(sync('WeChat', self.root)['output'])
        sdk = copy / 'Assets/WX-WASM-SDK-V2'
        sdk.mkdir()
        (sdk / 'local').write_text('retained')
        manifest = copy / 'Packages/manifest.json'
        data = json.loads(manifest.read_text())
        data['dependencies']['com.qq.weixin.minigame'] = 'file:../vendor/wechat'
        manifest.write_text(json.dumps(data))
        (copy / 'Library').mkdir()
        (copy / 'Library/local').touch()
        (self.root / old).unlink()
        (self.root / 'Sources/New.txt').write_text('new')
        shared = 'Assets/Game/Bootstrap/GameEntry.cs'
        (self.root / shared).write_text('latest')
        (copy / shared).write_text('local change')
        result = sync('WeChat', self.root)
        self.assertEqual('latest', (copy / shared).read_text())
        self.assertEqual('local change', (Path(result['backup']) / 'before' / shared).read_text())
        self.assertFalse((copy / old).exists())
        self.assertEqual('new', (copy / 'Sources/New.txt').read_text())
        self.assertEqual('retained', (sdk / 'local').read_text())
        self.assertTrue((copy / 'Library/local').exists())
        self.assertEqual('file:../vendor/wechat', json.loads(manifest.read_text())['dependencies']['com.qq.weixin.minigame'])
        mini = (copy / 'Assets/Settings/FrameworkSettings_MiniGame.asset.meta').read_text().splitlines()[1]
        self.assertIn(mini, (copy / 'Assets/Game/Scenes/Boot.unity').read_text())
        self.assertNotIn(mini, (self.root / 'Assets/Game/Scenes/Boot.unity').read_text())
        self.assertEqual(0, sync('WeChat', self.root)['updated'])
        (copy / shared).unlink()
        self.assertEqual(1, sync('WeChat', self.root)['updated'])
        with self.assertRaisesRegex(ValueError, 'main project'):
            sync('Android', copy)
        (copy / 'Temp').mkdir()
        (copy / 'Temp/UnityLockfile').touch()
        with self.assertRaisesRegex(ValueError, 'Close'):
            sync('WeChat', self.root)

    def test_douyin_editor_settings_stay_local_and_shared_guid_conflicts_stop_sync(self):
        from common.platform_sdk import copy_sdk_input
        from sync_profiles import STARK_SETTINGS
        self.initialize()
        donor = self.root.parent / 'donor'
        settings = donor / STARK_SETTINGS
        settings.parent.mkdir(parents=True)
        settings.write_text('original')
        settings.with_suffix('.asset.meta').write_text('guid: original')
        (settings.parent / 'Unexpected.cs').write_text('must not be copied')
        project = Path(sync('Douyin', self.root)['output'])
        copy_sdk_input(donor, project, STARK_SETTINGS)
        self.assertFalse((project / 'Assets/Editor/Unexpected.cs').exists())
        with self.assertRaisesRegex(ValueError, 'collides'):
            copy_sdk_input(donor, project, STARK_SETTINGS)
        (project / STARK_SETTINGS).write_text('local')
        guid = project / 'Assets/Editor.meta'
        for _ in range(2):
            sync('Douyin', self.root)
            self.assertEqual('local', (project / STARK_SETTINGS).read_text())
            self.assertEqual('guid: original', (project / (STARK_SETTINGS + '.meta')).read_text())
            self.assertEqual((self.root / 'Assets/Editor.meta').read_bytes(), guid.read_bytes())
        marker = project / '.hcgf-profile.json'
        state = json.loads(marker.read_text())
        del state['managed']['Assets/Editor.meta']
        marker.write_text(json.dumps(state))
        guid.write_text('guid: local')
        with self.assertRaisesRegex(ValueError, 'conflicts.*Editor.meta'):
            sync('Douyin', self.root)
        self.assertEqual('guid: local', guid.read_text())
        self.assertEqual('local', (project / STARK_SETTINGS).read_text())

    def test_refuses_unknown_targets_collisions_and_mixed_sdks(self):
        self.initialize()
        (self.profiles / 'Puzzle Studio_Android').mkdir(parents=True)
        with self.assertRaisesRegex(ValueError, 'unmanaged'):
            sync('Android', self.root)
        copy = Path(sync('Douyin', self.root)['output'])
        for base in (copy, self.root):
            (base / 'Assets/local.txt').write_text(str(base))
        with self.assertRaisesRegex(ValueError, 'conflicts'):
            sync('Douyin', self.root)
        (copy / 'Assets/WX-WASM-SDK-V2').mkdir()
        with self.assertRaisesRegex(ValueError, 'Unexpected SDK'):
            sync('Douyin', self.root)

    def test_modified_host_is_not_replaced(self):
        custom = self.root / 'Assets/Game/Bootstrap/SelectionInstaller.cs'
        custom.parent.mkdir()
        custom.write_text('// user code')
        self.assertIn('Existing file collision', self.initialize(ok=False).stderr)
        self.assertEqual('// user code', custom.read_text())
        self.assertFalse((self.root / 'game-profile.json').exists())

    def test_modified_boot_is_not_replaced(self):
        custom = self.root / 'Assets/Game/Scenes/Boot.unity'
        custom.write_text('// modified')
        self.assertIn('Modified starter', self.initialize(ok=False).stderr)
        self.assertEqual('// modified', custom.read_text())
        self.assertFalse((self.root / 'game-profile.json').exists())

    def test_documentation_links_survive_kit_trimming(self):
        self.initialize('--config', 'none')
        for doc in (ROOT / 'Docs').glob('*.md'):
            for link in re.findall(r'\]\(\.\./(Assets/[^)#]+)', doc.read_text()):
                self.assertTrue((self.root / link).exists(), f'{doc.name}: {link}')

    def test_upgrade_rejects_platform_copy(self):
        self.initialize('--module', 'ads', '--platform', 'Android')
        with self.assertRaisesRegex(ValueError, 'platform copy'):
            upgrade(self.profiles / 'Puzzle Studio_Android')

    def documented_game(self):
        for name in ('Docs', 'AGENTS.md', '.agents/skills'):
            source = ROOT / name
            if source.is_dir():
                shutil.copytree(source, self.root / name)
            else:
                shutil.copy2(source, self.root / name)
        self.initialize('--config', 'none', '--module', 'ads')
        return self.root.parent / 'Hybrid'

    def test_upgrade_retains_only_project_documentation(self):
        target = self.documented_game()
        (self.root / '.agents/private').write_text('local')
        docs = ['README.md', 'README.zh-CN.md', 'Docs', 'AGENTS.md', '.agents/skills']
        before = project_files.inventory(self.root, docs)
        plan = upgrade(self.root, cloud=True)
        self.assertFalse(target.exists())
        upgrade(self.root, target, cloud=True)
        self.assertEqual(before, project_files.inventory(target, docs))
        self.assertEqual(before, project_files.inventory(self.root, docs))
        self.assertFalse((target / '.agents/private').exists())
        self.assertIn('TargetPlatforms', plan['excluded'])
        self.assertIn('.hcgf', plan['excluded'])
        self.assertFalse([link for link in plan['existingBrokenLinks'] if not link.startswith('Tools/creation/offline/')])

    def test_upgrade_reports_old_links_and_blocks_new_breakage(self):
        target = self.documented_game()
        readme = self.root / 'README.md'
        readme.write_text('[custom](Docs/My%20Page.md#here) [old](missing.txt) [remote](https://example.org)')
        doc = self.root / 'Docs/My Page.md'
        doc.write_text('original')
        plan = upgrade(self.root, cloud=True)
        self.assertEqual([link for link in plan['existingBrokenLinks'] if not link.startswith('Tools/creation/offline/')],
                         ['README.md -> missing.txt'])
        (self.root / 'local.txt').write_text('not in copy')
        readme.write_text(readme.read_text() + ' [new](local.txt)')
        for dest in (None, target):
            with self.assertRaisesRegex(ValueError, 'README.md -> local.txt'):
                upgrade(self.root, dest, cloud=True)
        self.assertFalse(target.exists())
        readme.write_text('[custom](Docs/My%20Page.md#here) [old](missing.txt)')
        original = shutil.copytree
        def drop(src, dst, *args, **kwargs):
            result = original(src, dst, *args, **kwargs)
            if Path(src) == self.root / 'Docs':
                (Path(dst) / doc.name).unlink()
            return result
        with patch('upgrade_game.shutil.copytree', side_effect=drop):
            with self.assertRaisesRegex(ValueError, 'README.md -> Docs/My Page.md'):
                upgrade(self.root, target)
        self.assertFalse(target.exists())
        upgrade(self.root, target)
        self.assertEqual(doc.read_bytes(), (target / doc.relative_to(self.root)).read_bytes())

    def test_upgrade_respects_removed_docs_and_rejects_links_and_journals(self):
        target = self.documented_game()
        for name in ('README.md', 'README.zh-CN.md'):
            (self.root / name).write_text('Our own instructions')
        for name in ('Docs', '.agents'):
            shutil.rmtree(self.root / name)
        (self.root / 'AGENTS.md').unlink()
        for name in ('.agents', 'Docs', 'AGENTS.md'):
            path = self.root / name
            path.symlink_to(self.root.parent)
            with self.assertRaises(ValueError):
                upgrade(self.root, target)
            path.unlink()
        for name in ('.hcgf/adding-modules', 'TargetPlatforms/.Android-sync', 'IsolatedProjects/Profiles/.WeChat-sync'):
            path = self.root / name
            path.mkdir(parents=True)
            with self.assertRaisesRegex(ValueError, 'pending'):
                upgrade(self.root)
            path.rmdir()
        upgrade(self.root, target)
        self.assertFalse((target / 'Docs').exists())
        self.assertFalse((target / '.agents').exists())
        self.assertFalse((target / 'AGENTS.md').exists())

    def test_upgrade_stops_on_conflicting_settings_metadata_or_custom_wiring(self):
        target = self.documented_game()
        scope = self.root / 'Assets/Game/Bootstrap/SelectionInstaller.cs'
        for path, content, reason in [
                (scope, '// user wiring', 'manual merge'),
                (self.root / 'Assets/Settings/FrameworkSettings_App.asset', 'gameId: other', 'game ID'),
                (scope.with_suffix('.cs.meta'), None, 'metadata')]:
            with self.subTest(reason=reason):
                original = path.read_bytes()
                if content is None:
                    path.unlink()
                else:
                    path.write_text(content)
                with self.assertRaisesRegex(ValueError, reason):
                    upgrade(self.root, target)
                self.assertFalse(target.exists())
                path.write_bytes(original)
        collision = self.root / 'Assets/Game/Existing.meta'
        shutil.copy2(scope.with_suffix('.cs.meta'), collision)
        with self.assertRaisesRegex(ValueError, 'GUID collision'):
            upgrade(self.root, target)
        self.assertFalse(target.exists())

    def test_upgraded_copy_accepts_offline_module_and_recovers_isolated_sdk_input(self):
        from common.platform_sdk import copy_sdk_input
        from sync_profiles import STARK_SETTINGS
        target = self.documented_game()
        donor = Path(sync('Douyin', self.root)['output'])
        settings = donor / STARK_SETTINGS
        settings.parent.mkdir(parents=True, exist_ok=True)
        settings.write_text('synthetic input')
        settings.with_suffix('.asset.meta').write_text('guid: synthetic')
        upgrade(self.root, target, cloud=True)
        self.assertFalse((target / 'TargetPlatforms').exists())
        command = [sys.executable, '-B', 'Tools/manage_modules.py', '--add', 'toast']
        token = json.loads(subprocess.check_output(command, cwd=target))['token']
        subprocess.check_output(command + ['--apply', token], cwd=target)
        self.assertIn('toast', json.loads((target / 'game-profile.json').read_text())['resolvedModules'])
        copy = Path(sync('Douyin', target)['output'])
        copy_sdk_input(donor, copy, STARK_SETTINGS)
        sync('Douyin', target)
        self.assertEqual((copy / STARK_SETTINGS).read_text(), 'synthetic input')
        self.assertEqual((copy / (STARK_SETTINGS + '.meta')).read_text(), 'guid: synthetic')
        self.assertEqual(settings.read_text(), 'synthetic input')
        self.assertFalse((target / STARK_SETTINGS).exists())

    def test_upgrade_checks_docs_skills_and_agent_links_before_copy(self):
        target = self.documented_game()
        (self.root / 'local.txt').write_text('not shipped')
        for name in ['Docs/TESTING.md', 'AGENTS.md', '.agents/skills/hcgf-feature-scaffold/SKILL.md']:
            with self.subTest(name=name):
                path = self.root / name
                original = path.read_text()
                rel = os.path.relpath(self.root / 'local.txt', path.parent)
                path.write_text(original + f'\n[read here]({rel}#intro)\n')
                try:
                    with self.assertRaisesRegex(ValueError, re.escape(name + ' -> local.txt')):
                        upgrade(self.root)
                finally:
                    path.write_text(original)
        self.assertFalse(target.exists())

    def test_upgrade_rejects_bypassed_release_guard_and_damaged_identity(self):
        target = self.documented_game()
        guard = self.root / 'Assets/Editor/Validation/DevelopmentAdapterGuard.cs'
        settings = self.root / 'Assets/Settings/FrameworkSettings_App.asset'
        for path, data, error in (
                (guard, '// production ads only', 'development build guard'),
                (guard, None, 'development build guard'),
                (self.root / 'Assets/Game/Scenes/Boot.unity', None, 'required project file'),
                (settings.with_suffix('.asset.meta'), None, 'metadata'),
                (settings.with_suffix('.asset.meta'), 'guid: truncated', 'metadata'),
                (settings, settings.read_text() + '\n  gameId: other\n', 'game ID')):
            with self.subTest(file=path.name, error=error):
                old = path.read_bytes()
                if data is None:
                    path.unlink()
                else:
                    path.write_text(data)
                try:
                    with self.assertRaisesRegex(ValueError, error):
                        upgrade(self.root, cloud=True)
                finally:
                    path.write_bytes(old)
        self.assertFalse(target.exists())

    def test_upgrade_preserves_relocated_game_code_and_its_guid(self):
        target = self.documented_game()
        game = self.root / 'Assets/Game'
        for name in ('GameLifetimeScope.cs', 'GameLifetimeScope.cs.meta'):
            (game / 'Bootstrap' / name).rename(game / name)
        upgrade(self.root, target, cloud=True)
        for name in ('GameLifetimeScope.cs', 'GameLifetimeScope.cs.meta'):
            self.assertEqual((game / name).read_bytes(), (target / 'Assets/Game' / name).read_bytes())
            self.assertFalse((target / 'Assets/Game/Bootstrap' / name).exists())

    def test_upgrade_version_report_is_read_only(self):
        target = self.documented_game()
        path = self.root / 'game-profile.json'
        profile = json.loads(path.read_text())
        profile['generatorVersion'] = '1.0'
        path.write_text(json.dumps(profile))
        report = compatibility(self.root)
        self.assertFalse(report['supported'])
        self.assertTrue(report['readOnly'])
        self.assertEqual(report['reason'], 'missing_historical_baseline')
        with self.assertRaises(ValueError):
            upgrade(self.root, target)
        self.assertFalse(target.exists())
        self.assertEqual(json.loads(path.read_text()), profile)

    def test_shared_upgrade_keeps_platform_tools(self):
        custom = self.root / 'Assets/Game/Editor/MyLevelEditor.cs'
        custom.parent.mkdir()
        custom.write_text('// custom')
        self.initialize('--module', 'ads')
        target = self.root.parent / 'upgraded'
        result = upgrade(self.root, target)
        self.assertIn('iap', result['profile']['resolvedModules'])
        self.assertTrue((target / 'Tools/sync_profiles.py').is_file())
        self.assertEqual('// custom', (target / custom.relative_to(self.root)).read_text())
        self.assertTrue((target / 'Assets/Editor/Platforms/PlatformSyncWindow.cs').is_file())
        self.assertTrue((target / 'Assets/Editor/Validation/DevelopmentAdapterGuard.cs').is_file())
        self.assertFalse((target / 'Assets/Editor/Creation').exists())
        self.assertEqual((self.root / 'README.md').read_bytes(), (target / 'README.md').read_bytes())
        self.assertFalse((target / 'IsolatedProjects').exists())
        self.assertFalse((target / 'TargetPlatforms').exists())

    def test_transaction_restores_prior_bytes_on_io_error(self):
        self.initialize()
        copy = Path(sync('Android', self.root)['output'])
        paths = ['Assets/Game/Bootstrap/GameEntry.cs', 'Assets/Game/Bootstrap/GameLifetimeScope.cs']
        before = [f.read_bytes() for f in (copy / path for path in paths)]
        for name in paths:
            (self.root / name).write_text('new')
        original = project_files.atomic_copy
        def fail(source, target):
            if target == copy / paths[-1] and source.read_text() == 'new':
                raise OSError('injected')
            original(source, target)
        with patch.object(project_files, 'atomic_copy', fail), self.assertRaisesRegex(OSError, 'injected'):
            sync('Android', self.root)
        self.assertEqual(before, [(copy / path).read_bytes() for path in paths])
        sync('Android', self.root, recover=True)
        self.assertEqual(2, sync('Android', self.root)['updated'])

    @unittest.skipUnless(shutil.which(os.environ.get('HCGF_DOTNET', 'dotnet')) and
                         importlib.util.find_spec('openpyxl'), 'Requires .NET 10 and openpyxl')
    def test_in_place_excel(self):
        self.initialize('--config', 'excel', '--module', 'ads')
        original = project_files.inventory(self.root, ['Sources', 'Assets/Game/Data', 'Assets/Game/Core'])
        cmd = [sys.executable, 'Tools/manage_modules.py', '--add', 'iap']
        preview = json.loads(subprocess.check_output(cmd, cwd=self.root))
        subprocess.check_output(cmd + ['--apply', preview['token']], cwd=self.root)
        self.assertEqual(original, project_files.inventory(self.root, ['Sources', 'Assets/Game/Data', 'Assets/Game/Core']))
        source = self.root / 'Sources/ConfigSource'
        self.assertFalse((source / 'JSON').exists())
        self.assertTrue(list((source / 'Luban/Excels').rglob('*.xlsx')))
        subprocess.run([sys.executable, 'export_configs.py', '--check'], cwd=source, check=True, capture_output=True)
