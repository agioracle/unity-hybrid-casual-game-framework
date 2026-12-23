import json
import sys
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from subprocess import CompletedProcess

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.platforms import minigames as v


class VerificationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.project = self.root / 'IsolatedProjects/WeChatMiniGame'
        (self.project / 'ProjectSettings').mkdir(parents=True)
        (self.project / 'ProjectSettings/ProjectVersion.txt').write_text('m_EditorVersion: '+v.VERSION+'\n')
        (self.project / 'Assets/WX-WASM-SDK-V2').mkdir(parents=True)

    def test_workspace_cleanup_and_retained_export(self):
        logs = self.root / 'logs'
        unity = self.root / 'Unity'
        unity.touch()
        with v.workspace() as base:
            project = base / 'IsolatedProjects/WeChatMiniGame'
            exporter = project / 'Assets/MiniGameVerification/Editor/WeChatBatchExporter.cs'
            exporter.parent.mkdir(parents=True)
            exporter.touch()
            output = base / 'IsolatedProjects/Builds/WeChatMiniGame/minigame'
            output.mkdir(parents=True)
            (output / 'game.js').write_text('probe')
            result = dict(status='Passed', output=str(output))
            with patch.object(v, 'preflight', return_value=project), patch.object(v, 'run_process', return_value=0), \
                    patch.object(v, 'export_result', return_value=result):
                self.assertEqual(0, v.run_exports(base, ['wechat'], unity, logs=logs, retain_builds=True))
        self.assertFalse(base.exists())
        check = json.loads(next(logs.glob('exports-*/report.json')).read_text())['checks'][0]
        self.assertEqual('probe', (Path(check['output']) / 'game.js').read_text())

    def test_workspace_cleanup_on_failure(self):
        with self.assertRaisesRegex(RuntimeError, 'failed probe'):
            with v.workspace() as base:
                (base / 'Library').mkdir()
                raise RuntimeError('failed probe')
        self.assertFalse(base.exists())
        self.assertTrue(self.project.exists())

    def test_sample_sync_uses_game_fixture_and_respects_local_settings(self):
        fixture = self.root / 'Samples/Assets/Game'
        fixture.mkdir(parents=True)
        (fixture / 'sample.cs').write_text('fixture')
        (self.root / 'Assets/Game').mkdir(parents=True)
        (self.root / 'Assets/Game/host.cs').write_text('host')
        settings = 'Assets/Settings/FrameworkSettings_App.asset'
        for directory, value in [(self.root / 'Samples', 'default'), (self.project, 'provisioned')]:
            (directory / settings).parent.mkdir(parents=True)
            (directory / settings).write_text(value)
        with patch.object(v, 'SYNC_PATHS', ['Assets/Game', 'Assets/Settings']), patch.object(v, 'preflight', return_value=self.project):
            full = v.make_plan(self.root, ['wechat'])
            self.assertIn(settings, [x['path'] for x in full['changes']])
            plan = v.make_plan(self.root, ['wechat'], keep_settings=True)
            self.assertEqual(['Assets/Game/sample.cs'], [x['path'] for x in plan['changes']])
            v.apply_plan(self.root, plan)
            self.assertEqual('provisioned', (self.project / settings).read_text())
            self.assertEqual('fixture', (self.project / 'Assets/Game/sample.cs').read_text())

    def test_missing_required_project_is_blocked(self):
        with self.assertRaises(v.Blocked): v.preflight(self.root, 'douyin', False)

    def test_editor_lock_is_preserved(self):
        lock = self.project / 'Temp/UnityLockfile';lock.parent.mkdir();lock.write_text('owned')
        with self.assertRaises(v.Blocked): v.preflight(self.root, 'wechat', False)
        self.assertEqual('owned',lock.read_text())

    def test_stale_lock_requires_both_process_and_open_file_checks(self):
        lock = self.project / 'Temp/UnityLockfile'; lock.parent.mkdir(); lock.write_text('stale')
        with patch.object(v.subprocess, 'run', side_effect=[CompletedProcess([], 0, '', ''), CompletedProcess([], 1, '', '')]):
            self.assertEqual(self.project, v.preflight(self.root, 'wechat'))
        self.assertEqual('stale', lock.read_text())
        with patch.object(v.subprocess, 'run', side_effect=[CompletedProcess([], 0, '', ''), CompletedProcess([], 0, '123', '')]):
            with self.assertRaises(v.Blocked): v.preflight(self.root, 'wechat')

    def test_live_editor_without_lock_file_is_blocked(self):
        command = f'/Applications/Unity.app/Contents/MacOS/Unity -projectPath {self.project}'
        with patch.object(v.subprocess, 'run', return_value=CompletedProcess([], 0, command, '')):
            with self.assertRaises(v.Blocked): v.preflight(self.root, 'wechat')

    def test_validator_requires_completed_report_and_success_exit(self):
        p = self.root / 'validator.log'
        self.assertEqual('NotRun', v.asset_result(p, 0)['status'])
        p.write_text('[HCGF Validator] Scan Report (1 error(s), 0 warning(s)):')
        self.assertEqual('Failed', v.asset_result(p, 0)['status'])
        p.write_text('[HCGF Validator] Scan Report (0 error(s), 2 warning(s)):')
        self.assertEqual('Passed', v.asset_result(p, 0)['status'])
        self.assertEqual('Failed', v.asset_result(p, 1)['status'])

    def test_export_rejects_stale_or_missing_artifacts_despite_success_log(self):
        import os
        log = self.root / 'export.log'
        log.write_text('[HCGF.Export] WeChat DoExport finished with result: SUCCEED')
        output = self.root / 'output'
        output.mkdir()
        self.assertEqual('Failed', v.export_result(output, log, 'wechat', 0, 100)['status'])
        for relative in ['game.js', 'game.json', 'wasmcode/a.wasm', 'data-package/a.bin']:
            p = output / relative; p.parent.mkdir(exist_ok=True); p.write_text('artifact'); os.utime(p, (200, 200))
        result = v.export_result(output, log, 'wechat', 0, 100)
        self.assertEqual('Passed', result['status'])
        self.assertEqual(4, len(result['artifacts']))
        self.assertEqual('Failed', v.export_result(output, log, 'wechat', 0, 300)['status'])
        self.assertEqual('Failed', v.export_result(output, log, 'wechat', 1, 100)['status'])

    def test_export_preflight_failure_is_recorded_and_never_passes(self):
        import json
        unity = self.root / 'Unity'; unity.touch()
        with patch.object(v, 'preflight', side_effect=v.Blocked('Editor owns project')):
            self.assertEqual(1, v.run_exports(self.root, ['wechat'], unity))
        report = json.loads(next((self.root / 'IsolatedProjects/VerificationLogs').glob('exports-*/report.json')).read_text())
        self.assertEqual('Failed', report['status'])
        self.assertEqual('Blocked', report['checks'][0]['status'])

    def test_timeout_terminates_only_owned_process_and_never_accepts_old_xml(self):
        import sys
        import subprocess
        import json
        with (self.root / 'process.log').open('w') as output:
            with self.assertRaises(subprocess.TimeoutExpired):
                v.run_process([sys.executable, '-c', 'import time; time.sleep(30)'], output, 0.05)
        unity = self.root / 'Unity'; unity.touch()
        with patch.object(v, 'preflight', return_value=self.project), patch.object(v, 'run_process', side_effect=subprocess.TimeoutExpired('Unity', 1)):
            self.assertEqual(1, v.run_tests(self.root, ['wechat'], ['EditMode'], unity, timeout_seconds=1))
        report = json.loads(next((self.root / 'IsolatedProjects/VerificationLogs').glob('run-*/report.json')).read_text())
        self.assertEqual('Failed', report['status'])
        self.assertEqual('Unity process timed out', report['checks'][0]['reason'])

    def test_mid_run_preflight_failure_finishes_report(self):
        import json
        unity = self.root / 'Unity'; unity.touch()
        with patch.object(v, 'preflight', side_effect=[self.project, v.Blocked('Editor acquired project')]), patch.object(v, 'run_process', return_value=0):
            self.assertEqual(1, v.run_tests(self.root, ['wechat'], ['EditMode', 'PlayMode'], unity))
        report = json.loads(next((self.root / 'IsolatedProjects/VerificationLogs').glob('run-*/report.json')).read_text())
        self.assertEqual('Failed', report['status'])
        self.assertEqual('Blocked', report['checks'][1]['status'])

    def test_interrupt_stops_remaining_checks_and_finishes_report(self):
        import json
        unity = self.root / 'Unity'; unity.touch()
        with patch.object(v, 'preflight', return_value=self.project), patch.object(v, 'run_process', side_effect=KeyboardInterrupt):
            self.assertEqual(1, v.run_tests(self.root, ['wechat', 'douyin'], ['EditMode', 'PlayMode'], unity))
        report = json.loads(next((self.root / 'IsolatedProjects/VerificationLogs').glob('run-*/report.json')).read_text())
        self.assertEqual('Failed', report['status'])
        self.assertEqual(['Interrupted'], [c['status'] for c in report['checks']])

    def test_wrong_unity_and_mixed_sdk_are_blocked(self):
        version=self.project/'ProjectSettings/ProjectVersion.txt';version.write_text('m_EditorVersion: wrong')
        with self.assertRaises(v.Blocked): v.preflight(self.root,'wechat',False)
        version.write_text('m_EditorVersion: '+v.VERSION)
        (self.project/'Packages/com.bytedance.starksdk').mkdir(parents=True)
        with self.assertRaises(v.Blocked):v.preflight(self.root,'wechat',False)

    def test_symlink_escape_is_blocked(self):
        (self.project/'Assets/Game').symlink_to(self.root,target_is_directory=True)
        with self.assertRaises(v.Blocked):v.preflight(self.root,'wechat',False)

    def test_editor_timings_preserve_missing_allocation_counter_and_do_not_mask_failures(self):
        p = self.root / 'results.xml'
        p.write_text("""<test-run result="Failed" total="3" passed="2" failed="1" skipped="0">
            <test-case><output><![CDATA[
snapshot_kib=64 backend=memory samples=100 p50_ms=1.002 p95_ms=2.000 p99_ms=3.004 median_bytes=unavailable
]]></output></test-case>
            <test-case><output>snapshot_kib=256 backend=file samples=100 p50_ms=10.0 p95_ms=20.0 p99_ms=30.0 median_bytes=700</output></test-case>
            </test-run>""")
        check = v.test_result(p, 0)
        self.assertEqual('Failed', check['status'])
        memory, disk = check['snapshotTimings']
        self.assertIsNone(memory['medianAllocatedBytes'])
        self.assertEqual(3.004, memory['p99Ms'])
        self.assertEqual('file', disk['backend'])
        self.assertEqual(700, disk['medianAllocatedBytes'])

    def test_missing_zero_skipped_failed_results_never_pass(self):
        p=self.root/'results.xml'
        self.assertEqual('NotRun',v.test_result(p,0)['status'])
        for total,passed,failed,skipped,code in [(0,0,0,0,0),(2,1,0,1,0),(2,1,1,0,0),(1,1,0,0,1)]:
            p.write_text(f'<test-run result="Passed" total="{total}" passed="{passed}" failed="{failed}" skipped="{skipped}"/>')
            self.assertEqual('Failed',v.test_result(p,code)['status'])
        p.write_text('<test-run result="Passed" total="2" passed="2" failed="0" skipped="0"/>')
        self.assertEqual('Failed',v.test_result(p,0)['status'])
        good = '<test-case fullname="Tests.Probe.First" result="Passed"/>'
        second = good.replace('First', 'Second')
        for other in ('', good, second.replace('Passed', 'Skipped'), second.replace('Passed', 'Failed'), second):
            with self.subTest(other=other):
                p.write_text('<test-run result="Passed" total="2" passed="2" failed="0" skipped="0">' +
                             good + other + '</test-run>')
                self.assertEqual('Passed' if other == second else 'Failed', v.test_result(p, 0)['status'])

    def test_missing_sample_never_falls_back_to_host_game(self):
        (self.root / 'Assets/Game').mkdir(parents=True)
        with patch.object(v, 'SYNC_PATHS', ['Assets/Game']), patch.object(v, 'preflight', return_value=self.project):
            with self.assertRaisesRegex(v.Blocked, 'missing'):
                v.make_plan(self.root, ['wechat'])
            (self.root / 'game-profile.json').touch()
            with self.assertRaisesRegex(v.Blocked, 'uninitialized'):
                v.make_plan(self.root, ['wechat'])

    def test_evidence_is_separate_for_ci_attempts(self):
        with patch.dict('os.environ', HCGF_VERIFY_RUN='123-2'):
            self.assertEqual(self.root / 'IsolatedProjects/VerificationLogs/123-2', v.evidence_root(self.root))
        with patch.dict('os.environ', HCGF_VERIFY_RUN='../other'):
            with self.assertRaises(ValueError):
                v.evidence_root(self.root)

    def test_unfiltered_sdk_suite_needs_an_executed_platform_case(self):
        xml = self.root / 'tests.xml'
        xml.write_text('<test-run result="Passed" total="1" passed="1"><test-case fullname="Tests.WeChatSdkEditModeTests.Boot" result="Passed"/>'
                       '<output>DouyinSdkEditModeTests</output></test-run>')
        self.assertEqual('Passed', v.test_result(xml, 0, sdk='wechat')['status'])
        self.assertEqual('Failed', v.test_result(xml, 0, sdk='douyin')['status'])

    def test_changed_target_rejects_reviewed_plan_before_any_write(self):
        src=self.root/'Samples/Assets/Game/a.cs';src.parent.mkdir(parents=True);src.write_text('new')
        dest=self.project/'Assets/Game/a.cs';dest.parent.mkdir();dest.write_text('old')
        with patch.object(v,'SYNC_PATHS',['Assets/Game']), patch.object(v,'preflight',return_value=self.project):
            plan=v.make_plan(self.root,['wechat'])
            dest.write_text('independent change')
            with self.assertRaises(v.Blocked):v.apply_plan(self.root,plan)
            self.assertEqual('independent change',dest.read_text())

    def test_sync_backs_up_replacements_and_does_not_touch_sdk(self):
        src=self.root/'Samples/Assets/Game/a.cs';src.parent.mkdir(parents=True);src.write_text('new')
        dest=self.project/'Assets/Game/a.cs';dest.parent.mkdir();dest.write_text('old')
        sdk=self.project/'Assets/WX-WASM-SDK-V2/keep';sdk.write_text('sdk')
        with patch.object(v,'SYNC_PATHS',['Assets/Game']), patch.object(v,'preflight',return_value=self.project):
            v.apply_plan(self.root,v.make_plan(self.root,['wechat']))
        self.assertEqual('new',dest.read_text());self.assertEqual('sdk',sdk.read_text())
        self.assertEqual(['old'],[p.read_text() for p in (self.root/'IsolatedProjects/VerificationLogs').rglob('a.cs')])

if __name__=='__main__':unittest.main()
