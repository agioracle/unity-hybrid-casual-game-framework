import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from creation.game_plan import project_plan
from verification.architecture import authors, composition, score
from verification.architecture.core_inventory import classify
from verification.common.reports import digest
from verification.verify_architecture import behaviors, check_inventory
from verification.verify_sample import require_sample_assemblies
from verification.verify_creation import config_control


class ArchitectureTests(unittest.TestCase):
    def test_protocol_requires_execution_and_owner_isolation_evidence(self):
        from verification.verify_cloud_protocol import complete
        result = dict(status='Passed', checks=33, backend='local SQLite reference', transport='UnityWebRequest')
        self.assertFalse(complete(result, ''))
        log = ''.join(f'[Protocol] Passed unrelated {i}\n' for i in range(33))
        self.assertFalse(complete(result, log))
    def test_cookbook_matches_the_compiled_sample_and_both_languages(self):
        from verification.architecture.onboarding import blocks
        root = Path(__file__).resolve().parents[2]
        code = blocks(root)
        self.assertTrue((root / 'Samples/Assets/Game/Tests/Editor/ResultClickTests.cs').read_text().startswith(code[6]))

    def test_phase_six_rejects_partial_xml_and_unrelated_evidence(self):
        from verification.architecture.onboarding import unity_case
        with tempfile.TemporaryDirectory() as tmp:
            logs = Path(tmp)
            xml = logs / 'gift.xml'
            def run(result='Passed', total=1, marker='gift', negative=False):
                status = 'Failed' if negative else 'Passed'
                root = ET.Element('test-run', result=status, total=str(total), skipped='0',
                                  passed=str(0 if negative else total), failed=str(int(negative)))
                ET.SubElement(root, 'output').text = 'gift'
                case = ET.SubElement(root, 'test-case', fullname='Game.Tests.PlayMode.Probe', result=result)
                ET.SubElement(case, 'output').text = marker
                if negative:
                    ET.SubElement(ET.SubElement(case, 'failure'), 'message').text = (
                        'No such registration of type: Game.Features.Score.ScoreReward')
                ET.ElementTree(root).write(xml)
                unity_case(None, logs, lambda *_: 2 if negative else 0, lambda *a, **k: None,
                     'gift', 'Probe', marker='gift', negative=negative)
            run()
            for args in (dict(total=2), dict(result='Skipped'), dict(marker='other'),
                         dict(marker='gift twice'), dict(result='Failed', negative=True)):
                with self.subTest(args=args), self.assertRaises(ValueError):
                    run(**args)

    def test_recovery_must_precede_manual_retry_and_never_redispatch(self):
        from verification.architecture.onboarding import check_confirmation
        with tempfile.TemporaryDirectory() as tmp:
            xml = Path(tmp) / 'orders.xml'
            events = ['HCGF dispatched order', 'HCGF confirmation lost', 'HCGF recovered confirmation',
                      'HCGF second boot ready', 'HCGF idempotent recovery']
            def verify(sequence):
                root = ET.Element('test-run')
                ET.SubElement(ET.SubElement(root, 'test-case'), 'output').text = '\n'.join(sequence)
                ET.ElementTree(root).write(xml)
                check_confirmation(xml)
            verify(events)
            for sequence in [events[:2] + [events[3], events[2], events[4]], events + [events[0]], events[:-1]]:
                with self.assertRaises(ValueError):
                    verify(sequence)

    def test_sample_cannot_silently_skip_frozen_or_new_runtime_assemblies(self):
        with self.assertRaisesRegex(RuntimeError, 'HCGF.Cloud.*HCGF.Rewind'):
            require_sample_assemblies(['HCGF.Core'])

    def test_peer_check_cannot_skip_the_game_assembly(self):
        root = Path(__file__).resolve().parents[2]
        names = {json.loads(p.read_text())['name'] for folder in
                 ('Samples/Assets/Game', 'Packages/com.hcgf.framework/Runtime', 'Assets/Template/Modules')
                 for p in (root / folder).rglob('*.asmdef')}
        require_sample_assemblies(names)
        with self.assertRaisesRegex(RuntimeError, r'Game\.Features'):
            require_sample_assemblies(names - {'Game.Features'})

    def test_generated_boot_requires_selected_steps_and_save_before_recovery(self):
        order = dict(PlatformBootStep=0, SafeAreaBootStep=1, SessionBootStep=10, SaveBootStep=300)
        composition.check_boot('no-config', order)
        with self.assertRaisesRegex(ValueError, 'AdsBootStep'):
            composition.check_boot('ads-only', order)
        order.update(AdsBootStep=1, GameConfigBootStep=199, LocalConfigBootStep=200, AccountBindingBootStep=20,
                     DevelopmentLogin=400, StoreRecovery=401)
        composition.check_boot('hybrid', order)
        for step, value in [('AccountBindingBootStep', 300), ('StoreRecovery', 399), ('DevelopmentLogin', 299)]:
            with self.subTest(step=step), self.assertRaisesRegex(ValueError, step):
                composition.check_boot('hybrid', dict(order, **{step: value}))

    def test_missing_duplicate_and_wrong_override_are_distinct(self):
        profile = project_plan('game.test', ['ads'], 'Shared', 'none')
        rows = composition.compare(profile, {})
        expected = {row['capability']: row['expected'] for row in rows}
        self.assertIn('hcgf.ads/HCGF.Platform.IAdProvider', expected)
        self.assertIn('hcgf.template.monetization/HCGF.Template.Monetization.IMonetizationService', expected)
        expected.pop('hcgf.audio/HCGF.Audio.IAudioService')
        expected['hcgf.platform/HCGF.Platform.IPlatformService'] = 'Game.Fake.AppPlatformService'
        expected['unexpected/HCGF.Audio.IAudioService'] = 'SecondProvider'
        errors = {row['capability'] for row in composition.compare(profile, expected)
                  if row['actual'] != row['expected']}
        self.assertEqual({'hcgf.audio/HCGF.Audio.IAudioService', 'hcgf.platform/HCGF.Platform.IPlatformService',
                          'unexpected/HCGF.Audio.IAudioService'}, errors)

    def test_config_control_rejects_swapped_localization_bindings(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp)
            (project / 'Sources/ConfigSource/JSON').mkdir(parents=True)
            bindings = []
            for field, filename in [('settingsJson', 'Tables/settings.json'),
                                    ('locZhJson', 'Localization/loc_en.json'),
                                    ('locEnJson', 'Localization/loc_zh.json')]:
                path = Path('Assets/Game/Data/Configs') / filename
                (project / path).parent.mkdir(parents=True, exist_ok=True)
                (project / path).touch()
                bindings.append(dict(field=field, path=path.as_posix()))
            report = json.dumps(dict(status='Passed', changed=[], bindings=bindings))
            with patch('verification.verify_creation.subprocess.check_output', return_value=report):
                with self.assertRaisesRegex(ValueError, 'bindings'):
                    config_control(project, 'localization-only')

    def test_selection_cannot_silently_drop_a_dependency_or_add_tables(self):
        for name, (config, modules) in composition.PROFILES.items():
            profile = project_plan('game.test', modules, 'Shared', config)
            composition.check_selection(name, profile)
            if config == 'none':
                profile['resolvedModules'].append('tables')
            else:
                profile['resolvedModules'].remove('account' if name == 'hybrid' else 'localization')
            with self.assertRaisesRegex(ValueError, name):
                composition.check_selection(name, profile)

    @patch('verification.verify_architecture.control_digest', return_value='current')
    @patch('verification.verify_architecture.CASES', {'merge': None})
    def test_unrelated_green_xml_does_not_satisfy_controls(self, _digest):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            report = directory / 'report.json'
            report.write_text('{"status":"Passed"}')
            with self.assertRaisesRegex(ValueError, 'full composition'):
                behaviors(directory, directory)
            xml = directory / 'merge.xml'
            xml.write_text('<test-run result="Passed" total="1" passed="1" failed="0" skipped="0">'
                           '<test-case name="MergeUndoAndReloadOneCheckpoint" result="Passed" '
                           'fullname="Other.MergeUndoAndReloadOneCheckpoint"/></test-run>')
            data = dict(status='Passed', fullMatrix=True, selected=['merge'], target='desktop',
                        checks=[dict(composition='merge', status='Passed', exitCode=0, total=1, xmlSha256=digest(xml))])
            report.write_text(json.dumps(data))
            with self.assertRaisesRegex(ValueError, 'input fingerprint'):
                behaviors(directory, directory)
            report.write_text(json.dumps(dict(data, inputsSha256='current')))
            with self.assertRaisesRegex(ValueError, 'MergeUndo'):
                behaviors(directory, directory)
            xml.write_text(xml.read_text().replace('Other.', 'HCGF.Tests.MergeTests.'))
            with self.assertRaisesRegex(ValueError, 'XML differs'):
                behaviors(directory, directory)

    def test_architecture_requires_inventory_from_the_same_contract_run(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            inventory = root / 'core-inventory.json'
            inventory.write_text('{"Clock":{"category":"pure"}}')
            check = dict(step='Contracts', status='Passed', coreTypes={'pure': 1, 'runtime': 0})
            report = dict(checks=[check], coreInventorySha256=digest(inventory))
            check_inventory(root, report)
            check['coreTypes'] = {'pure': 0, 'runtime': 1}
            with self.assertRaisesRegex(ValueError, 'counts'):
                check_inventory(root, report)
            inventory.write_text('{"Clock":{"category":"runtime"}}')
            with self.assertRaisesRegex(ValueError, 'modified'):
                check_inventory(root, report)
            report['checks'] = []
            report['coreInventorySha256'] = digest(inventory)
            with self.assertRaisesRegex(ValueError, 'contract check'):
                check_inventory(root, report)

    def test_missing_nested_type_fails_inventory(self):
        with tempfile.TemporaryDirectory() as tmp:
            inventory = Path(tmp) / 'core.json'
            inventory.write_text('{}')
            with self.assertRaisesRegex(ValueError, 'RegenResult'):
                classify(inventory, ['HCGF.Core|type|Structure|Public:sealed=True|HCGF.Core.OfflineRegenClock.RegenResult|'])

    def test_score_evidence_requires_both_boot_passes_and_the_original_record(self):
        with tempfile.TemporaryDirectory() as tmp:
            xml = Path(tmp) / 'score.xml'
            case = ET.Element('test-case', result='Passed', fullname='Game.Tests.PlayMode.StarterPlayTests.BootInteractAndReload')
            output = ET.SubElement(case, 'output')
            entry = dict(moduleId='game.score', saveKey='score.best', schemaVersion=2,
                         resetPolicy=1, syncEligible=False, payload='{"points":11}')

            def read(*rows):
                output.text = '\n'.join(f'HCGF_SCORE {index} {json.dumps(row)}' for index, row in rows)
                ET.ElementTree(case).write(xml)
                return score.entries(xml, 11)

            self.assertEqual(entry, read((0, entry), (1, entry)))
            for invalid in [dict(entry, saveKey='other'), dict(entry, schemaVersion=1), dict(entry, moduleId='game'),
                            dict(entry, resetPolicy=True), dict(entry, syncEligible=0), dict(entry, syncEligible=True),
                            {k: v for k, v in entry.items() if k != 'resetPolicy'},
                            dict(entry, payload='{"points":0}')]:
                with self.assertRaises(ValueError):
                    read((0, invalid), (1, invalid))
            with self.assertRaises(ValueError):
                read((0, entry), (1, dict(entry, syncEligible=True)))
            with self.assertRaises(ValueError):
                read((0, entry), (0, entry))
            with self.assertRaises(ValueError):
                read((0, entry))
            case.set('result', 'Failed')
            with self.assertRaises(ValueError):
                read((0, entry), (1, entry))
            case.set('result', 'Passed')
            case.set('fullname', 'UnrelatedPassingTest')
            with self.assertRaises(ValueError):
                read((0, entry), (1, entry))

    def test_score_feature_inventory_includes_metadata_and_rejects_missing_pairs(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp).resolve()
            for root in score.ROOTS:
                (project / root).mkdir(parents=True)
                (project / root.with_suffix('.meta')).write_text('folder')
            path = score.FEATURES / 'Score/ScoreProgress.cs'
            (project / path).write_text('probe')
            meta = path.with_suffix('.cs.meta')
            (project / meta).write_text('original')
            before = score.files(project)
            self.assertIn(str(meta), before)
            (project / meta).write_text('new')
            self.assertNotEqual(before, score.files(project))
            (project / meta).unlink()
            with self.assertRaisesRegex(ValueError, 'ScoreProgress'):
                score.files(project)
            (project / path).unlink()
            (project / meta).write_text('orphan')
            with self.assertRaisesRegex(ValueError, 'Orphan'):
                score.files(project)

    def test_score_negative_compile_rejects_unrelated_failures(self):
        errors = [f"Assets/Game/Features/{name}/Scripts/{name}Scoring.cs(1,21): error CS0234: "
                  "'Score' does not exist in 'HCGF.Template'" for name in ('Idle', 'Merge')]
        self.assertEqual(errors, score.score_errors(errors * 2))
        self.assertFalse(score.score_errors(errors[:1]))
        self.assertFalse(score.score_errors(errors + ['Other.cs(1,2): error CS1002: ; expected']))
        self.assertFalse(score.score_errors([line.replace('HCGF.Template', 'Game.Other') for line in errors]))

    def test_score_trim_keeps_the_played_game_and_detects_residue(self):
        with tempfile.TemporaryDirectory() as tmp:
            full, bare = (Path(tmp).resolve() / n for n in ('played', 'trimmed'))
            authors.distribution(full)
            cmd, _ = authors.preview(full, False, ['wallet'])
            subprocess.run(cmd[:-1], cwd=full, stdout=subprocess.DEVNULL, check=True)
            score.instrument(full)
            wallet = score.files(full)
            wiring = {p: (full / p).read_bytes() for p in score.WIRING}
            installed = score.install(full)
            score.add_features(full)
            for name in score.CONSUMERS:
                (full / score.FEATURES / (name + '.meta')).write_text('fixture')
            (full / score.ARCHIVE).write_bytes(b'played')
            (full / 'Library').mkdir()
            parked = score.trim(full, bare, wiring)
            self.assertFalse((bare / 'Library').exists())
            self.assertEqual(b'played', (bare / score.ARCHIVE).read_bytes())
            self.assertTrue((parked / authors.KITS / 'Score/ScoreInstaller.cs').is_file())
            score.compare(bare, wallet)
            self.assertEqual(installed, score.install(bare))
            expected = score.files(bare)
            for path in (score.LOADER, score.SCOPE, score.FEATURES / 'Game.Features.asmdef',
                         authors.KITS / 'Score/ScoreInstaller.cs.meta', Path('Assets/Unexpected.dll')):
                file = bare / path
                original = file.read_bytes() if file.exists() else None
                file.write_bytes(b'changed')
                with self.assertRaisesRegex(ValueError, path.name):
                    score.compare(bare, expected)
                if original is not None:
                    file.write_bytes(original)

    def test_each_author_kit_can_ship_without_the_other(self):
        for module in authors.SELECTION:
            with self.subTest(module=module), tempfile.TemporaryDirectory() as tmp:
                outputs = []
                for add in (False, True):
                    game = Path(tmp).resolve() / str(add)
                    authors.distribution(game)
                    cmd, plan = authors.preview(game, add, [module])
                    apply = cmd + ['--apply', plan['token']] if add else cmd[:-1]
                    subprocess.run(apply, cwd=game, stdout=subprocess.DEVNULL, check=True)
                    outputs.append(authors.installed(game, [module]))
                self.assertEqual(*outputs)

    def test_publication_and_offline_install(self):
        with tempfile.TemporaryDirectory() as tmp:
            direct, added = (Path(tmp).resolve() / name for name in ('direct', 'offline'))
            authors.distribution(direct)
            cmd, plan = authors.preview(direct, False)
            self.assertFalse((direct / 'game-profile.json').exists())
            self.assertIn('Score', plan['kits'])
            subprocess.run(cmd[:-1], cwd=direct, stdout=subprocess.DEVNULL, check=True)
            authors.distribution(added)
            cmd, preview = authors.preview(added, True)
            before = authors.snapshot(added)
            self.assertEqual(authors.SELECTION, preview['added'])
            cache = added / 'Tools/creation/offline' / authors.KITS / 'Score/ScoreInstaller.cs'
            script = cache.read_bytes()
            cache.unlink()
            rejected = subprocess.run(cmd, cwd=added, capture_output=True, text=True)
            self.assertNotEqual(0, rejected.returncode)
            self.assertIn('ScoreInstaller.cs', rejected.stderr)
            cache.write_bytes(script)
            catalog = added / authors.CATALOG
            old = catalog.read_text()
            edited = json.loads(old)
            edited['modules'][-1]['description'] = 'Changed after preview'
            catalog.write_text(json.dumps(edited))
            apply = cmd + ['--apply', preview['token']]
            rejected = subprocess.run(apply, cwd=added, capture_output=True, text=True)
            self.assertNotEqual(0, rejected.returncode)
            self.assertIn('Preview again', rejected.stderr)
            self.assertEqual(before, authors.snapshot(added))
            self.assertFalse((added / authors.KITS / 'Score').exists())
            catalog.write_text(old)
            subprocess.run(apply, cwd=added, stdout=subprocess.DEVNULL, check=True)
            self.assertEqual(before, authors.snapshot(added))
            self.assertEqual(authors.installed(direct), authors.installed(added))
