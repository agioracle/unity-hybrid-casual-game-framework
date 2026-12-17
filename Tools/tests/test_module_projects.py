import importlib.util
import itertools
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from creation import generator as game
from creation.game_plan import CATALOG, TARGETS, assembly_graph, closure, dependency_labels, project_plan, resolve_modules
from upgrade_game import upgrade


class ModuleProjects(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.project = self.base / 'New game'
        self.rows = json.loads(CATALOG.read_text())['modules']

    def test_every_capability_combination(self):
        options = [m['id'] for m in self.rows if m['group'] not in ('Internal', 'Required', 'Included')]
        graph, paths = assembly_graph()
        for size in range(len(options) + 1):
            for selection in itertools.combinations(options, size):
                for mode in ('none', 'json', 'excel'):
                    items, _ = resolve_modules(self.rows, selection, mode)
                    ids = [x['id'] for x in items]
                    self.assertEqual(len(ids), len(set(ids)))
                    self.assertEqual('account' in ids, bool({'account', 'iap', 'cloud'} & set(selection)))
                    self.assertEqual('config' in ids, mode != 'none')
                    self.assertEqual('debug' in ids, 'debug' in selection)
                    self.assertTrue({'network', 'audio', 'utility-ai', 'rewind'} <= set(ids))
                    self.assertEqual('remote' in ids, 'remote' in selection)
                    self.assertEqual('ads' in ids, 'ads' in selection)
                    self.assertEqual('cloud' in ids, 'cloud' in selection)
                    assemblies, _ = closure(graph, [a for m in items for a in m['assemblies']])
                    self.assertTrue(all(a in paths for a in assemblies))

    def test_closure_rejects_invalid_catalog(self):
        for graph in [{'a': ['b'], 'b': ['a']}, {'a': ['missing']}]:
            with self.assertRaises(ValueError):
                closure(graph, ['a'])
        for extra in [{'conflicts': ['quests']}, {'installer': 'HCGF.Template.LiveOps.QuestInstaller'}]:
            with self.assertRaises(ValueError):
                resolve_modules(self.rows + [dict(id='bad', group='advanced', **extra)], ['quests', 'bad'], 'none')
        for key in ['merging', 'core', 'config', 'entitlements']:
            with self.assertRaises(ValueError):
                project_plan('game.test', [key])

    def test_selection_order_shared_kits_and_reasons(self):
        first = project_plan('game.test', ['cloud', 'iap', 'quests', 'checkin', 'cloud'])
        self.assertEqual(first, project_plan('game.test', ['iap', 'cloud', 'checkin', 'quests']))
        self.assertEqual(['LiveOps', 'Monetization/Entitlements'], first['kits'])
        self.assertIn('Account ← cloud, iap', first['dependencies'])
        explicit = project_plan('game.test', ['account'])
        self.assertIn('account', explicit['requestedModules'])
        self.assertIn('network', explicit['resolvedModules'])
        self.assertIn('HCGF.Network', explicit['assemblies'])

    def test_dependency_labels_exclude_explicit_choices_and_merge_shared_reasons(self):
        for mode in ('json', 'excel'):
            profile = project_plan('game.test', config=mode)
            self.assertEqual([], dependency_labels(profile))
            self.assertEqual([], profile['dependencies'])
        self.assertEqual([], dependency_labels(project_plan('game.test', config='none')))
        profile = project_plan('game.test', ['iap', 'ads', 'account', 'cloud'])
        self.assertCountEqual([
            'Purchase entitlements\n    Required by Advertising, In-app purchases',
        ], dependency_labels(profile))
        self.assertEqual(['Account\n    Required by Cloud save, In-app purchases'],
                         dependency_labels(project_plan('game.test', ['cloud', 'iap'], config='none'),
                                           installed=['entitlements']))

    def test_previous_cli_flags_are_idempotent(self):
        flags = ['audio', 'network', 'utility-ai', 'rewind']
        self.assertEqual(project_plan('game.test'), project_plan('game.test', flags))
        profile = project_plan('game.test', ['account'], config='none')
        self.assertEqual([], profile['kits'])
        self.assertNotIn('remote', profile['resolvedModules'])
        self.assertNotIn('cloud', profile['resolvedModules'])

    def test_builtins_without_optional_kits(self):
        for platform in TARGETS:
            p = project_plan('game.test', platform=platform)
            output = game.generate(self.base / platform, p)
            self.assertIn('HCGF.Audio', p['assemblies'])
            self.assertTrue({'network', 'audio', 'utility-ai', 'rewind'} <= set(p['resolvedModules']))
            self.assertFalse((output / 'Assets/Template').exists())
            self.assertFalse((output / 'Assets/Game/Editor').exists())
            editor = json.loads((output / game.EDITOR / 'HCGF.Project.Editor.asmdef').read_text())
            self.assertEqual(['Editor'], editor['includePlatforms'])
            self.assertEqual({'UniTask', 'HCGF.Editor'}, set(editor['references']))
            self.assertFalse((output / game.EDITOR / 'Creation').exists())
            self.assertFalse(list((output / 'Assets').rglob('.gitkeep')))
            self.assertIn(TARGETS[platform], (output / 'Assets/Editor/Platforms/ApplyTarget.cs').read_text())
            manifest = json.loads((output / 'Packages/manifest.json').read_text())['dependencies']
            package = 'com.unity.nuget.newtonsoft-json'
            self.assertEqual(platform == 'Douyin', package in manifest)
            if platform == 'Douyin':
                lock = json.loads((output / 'Packages/packages-lock.json').read_text())['dependencies']
                self.assertEqual('3.2.1', manifest[package])
                self.assertEqual(manifest[package], lock[package]['version'])
            if platform == 'iOS':
                self.assertIn('iOSTargetOSVersionString: 15.0', (output / 'ProjectSettings/ProjectSettings.asset').read_text())
            features = output / game.GAME / 'Features'
            self.assertEqual({'Startup'}, {folder.name for folder in features.iterdir() if folder.is_dir()})
            self.assertFalse((output / game.SOURCE / 'Luban').exists())
            self.assertNotIn('integritySalt', (output / 'game-profile.json').read_text())
            self.assertIn('configs.Register', (output / game.GAME / 'Core/Configs/Generated/ConfigManifest.cs').read_text())

    def test_config_editor_reports(self):
        for kind, directory in [('json', 'JSON'), ('excel', 'Luban/Excels')]:
            root = game.generate(self.base / kind, project_plan('game.test', config=kind))
            command = [sys.executable, '-B', str(root / game.SOURCE / 'export_configs.py')]
            self.assertEqual(subprocess.check_output(command + ['--source-dir'], text=True).strip(), directory)
            report = json.loads(subprocess.check_output(command + ['--check', '--bindings']))
            manifest = (root / game.GAME / 'Data/ConfigManifest.asset').read_text()
            self.assertEqual(len(report['bindings']), 3)
            for item in report['bindings']:
                guid = (root / (item['path'] + '.meta')).read_text().split('guid: ')[1].splitlines()[0]
                self.assertIn(item['field'] + ': {fileID: 4900000, guid: ' + guid, manifest)
            code = (root / game.GAME / 'Core/Configs/Generated/ConfigManifest.cs').read_text()
            self.assertNotIn('CreateAssetMenu', code)
            table = root / report['bindings'][0]['path']
            table.write_text('[]')
            check = subprocess.run(command + ['--check', '--bindings'], capture_output=True)
            self.assertEqual(check.returncode, 1)
            self.assertEqual(table.read_text(), '[]')

    def test_generated_table_registration_tracks_schema_changes(self):
        output = game.generate(self.project, project_plan('game.test'))
        folder = output / game.SOURCE / 'JSON'
        path = folder / 'schema.json'
        schema = json.loads(path.read_text())
        original = schema['tables'][0]
        schema['tables'].append(dict(original, name='OtherTable', constant='OtherLocation',
                                     location='Configs/other', manifestField='other', file='other.json'))
        shutil.copy2(folder / 'settings.json', folder / 'other.json')
        path.write_text(json.dumps(schema))
        game.export(output, 'json')
        manifest = output / game.GAME / 'Core/Configs/Generated/ConfigManifest.cs'
        self.assertIn('configs.Register(@OtherLocation, @OtherTable.Parse)', manifest.read_text())
        schema['tables'].pop()
        (folder / 'other.json').unlink()
        path.write_text(json.dumps(schema))
        game.export(output, 'json')
        self.assertNotIn('OtherTable', manifest.read_text())

    def test_no_config_ads_and_quests(self):
        p = project_plan('game.test', ['ads', 'quests'], config='none')
        info = game.preview(p, self.project)
        self.assertFalse(self.project.exists())
        folder = game.generate(self.project, p, info['token'])
        self.assertFalse((folder / 'Sources').exists())
        self.assertFalse((folder / game.EDITOR / 'Config/ConfigManifestRefreshTool.cs').exists())
        self.assertNotIn('configManifest', (folder / game.GAME / 'Scenes/Boot.unity').read_text())
        code = (folder / game.GAME / 'Bootstrap/SelectionInstaller.cs').read_text()
        self.assertNotIn('RemoteConfig', code)
        self.assertIn('QuestInstaller', code)
        self.assertNotIn('CheckInInstaller', code)
        self.assertNotIn('AccountInstaller', code)

    def test_independent_config_installers_with_and_without_ads(self):
        for mode, remote, ads in itertools.product(('none', 'json', 'excel'), (False, True), (False, True)):
            selection = (['remote'] if remote else []) + (['ads'] if ads else [])
            profile = project_plan('game.test', selection, config=mode)
            self.assertEqual('2.2', profile['generatorVersion'])
            self.assertEqual(['Purchase entitlements\n    Required by Advertising'] if ads else [],
                             dependency_labels(profile))
            self.assertNotIn('account', profile['resolvedModules'])
            script = game.module_scripts(profile)[game.GAME / 'Bootstrap/SelectionInstaller.cs']
            self.assertEqual(int(remote), script.count('new HCGF.Config.RemoteConfigInstaller()'))
            self.assertEqual(int(mode != 'none'), script.count('new HCGF.Config.LocalConfigInstaller()'))
            self.assertNotIn('new HCGF.Config.ConfigInstaller()', script)
            self.assertNotIn('FetchAsync', script)

    def test_legacy_combined_configuration_is_preserved(self):
        for version in ('2.0', '2.1'):
            for mode in ('none', 'json', 'excel'):
                p = project_plan('game.test', ['ads'], config=mode, version=version)
                code = game.module_scripts(p)[game.GAME / 'Bootstrap/SelectionInstaller.cs']
                self.assertIn('remote', p['resolvedModules'])
                self.assertEqual(mode != 'none', 'new HCGF.Config.ConfigInstaller()' in code)
                self.assertEqual(mode == 'none', 'Register<HCGF.Config.RemoteConfigService>' in code)
                self.assertNotIn('RemoteConfigInstaller', code)
            with self.assertRaisesRegex(ValueError, 'non-selectable'):
                project_plan('game.test', ['remote'], version=version)

    def test_stale_preview_and_rollback(self):
        profile = project_plan('game.test')
        with self.assertRaisesRegex(ValueError, 'Preview again'):
            game.generate(self.project, profile, 'stale')
        with patch.object(game, 'export', side_effect=ValueError('bad table')):
            with self.assertRaisesRegex(ValueError, 'bad table'):
                game.generate(self.project, profile)
        self.assertEqual([], list(self.base.iterdir()))
        self.project.mkdir()
        stage = self.base / 'stage'
        stage.mkdir()
        with self.assertRaises(OSError):
            game.publish(stage, self.project)
        self.assertTrue(stage.exists())

    @unittest.skipUnless(shutil.which(os.environ.get('HCGF_DOTNET', 'dotnet')) and
                         importlib.util.find_spec('openpyxl'), 'Excel requires .NET 10 and openpyxl')
    def test_excel_keeps_one_source_and_upgrade_preserves_workbooks(self):
        game.generate(self.project, project_plan('game.test', ['ads'], config='excel'))
        self.assertFalse((self.project / game.SOURCE / 'JSON').exists())
        books = list(self.project.rglob('*.xlsx'))
        self.assertTrue(books)
        target = self.base / 'hybrid'
        upgrade(self.project, target)
        for book in books:
            self.assertEqual(book.read_bytes(), (target / book.relative_to(self.project)).read_bytes())

    def test_upgrade_custom_game_entry_and_conflicts(self):
        game.generate(self.project, project_plan('game.test', ['ads']))
        target = self.base / 'hybrid'
        entry = game.GAME / 'Bootstrap/GameEntry.cs'
        (self.project / entry).write_text('// custom gameplay')
        result = upgrade(self.project, target, cloud=True)
        self.assertIn('cloud', result['profile']['requestedModules'])
        self.assertIn('account', result['profile']['resolvedModules'])
        for path in [entry, game.GAME / 'Scenes/Boot.unity', 'Assets/Settings/FrameworkSettings_App.asset']:
            self.assertEqual((self.project / path).read_bytes(), (target / path).read_bytes())
        (self.project / game.GAME / 'Bootstrap/SelectionInstaller.cs').write_text('// customized')
        with self.assertRaisesRegex(ValueError, 'manual merge'):
            upgrade(self.project)
