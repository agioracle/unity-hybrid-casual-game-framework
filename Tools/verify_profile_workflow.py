#!/usr/bin/env python3
"""Verify multi-profile initialization, reload and complete sync in a disposable host only."""
import json
import shutil
import sys
import time

from sync_profiles import SHARED, sync_all
from verify_minigames import ROOT, UNITY, run_process, test_result, asset_result, preflight
from verify_generated_platforms import SDK_INPUTS, copy_sdk_input


def main():
    stamp = str(time.time_ns())
    host = ROOT / 'IsolatedProjects' / ('Workflow-' + stamp)
    logs = ROOT / 'IsolatedProjects/VerificationLogs' / ('workflow-' + stamp)
    logs.mkdir(parents=True)
    host.mkdir()
    print('Evidence:', logs, flush=True)
    report = {'status': 'Failed', 'host': str(host), 'checks': []}

    def run(folder, name, *flags):
        if (folder / 'Temp/UnityLockfile').exists():
            raise RuntimeError('Editor lock: ' + str(folder))
        if not (folder / 'Library/PackageCache').exists() and (ROOT / 'Library/PackageCache').exists():
            shutil.copytree(ROOT / 'Library/PackageCache', folder / 'Library/PackageCache')
        log = logs / (name + '.log')
        command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(folder), *flags, '-logFile', str(log)]
        with (logs / (name + '.stdout')).open('w') as output:
            code = run_process(command, output, 420)
        if code:
            raise RuntimeError('Failed Unity step: ' + name)
        return log

    def record(name, result):
        report['checks'].append(dict(name=name, **result))
        print(name, result['status'], flush=True)
        if result['status'] != 'Passed':
            raise RuntimeError('Invalid report: ' + name)

    def test(folder, name, flags=()):
        xml = logs / (name + '.xml')
        run(folder, name, *flags, '-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'StarterPlayTests',
            '-testResults', str(xml))
        record(name, test_result(xml, 0))
        check = name + '-assets'
        log = run(folder, check, *flags, '-quit', '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch')
        record(check, asset_result(log, 0))

    try:
        for name in SHARED:
            if name in ('game-profile.json', 'game-platforms.json'):
                continue
            path = ROOT / name
            if path.is_dir():
                shutil.copytree(path, host / name, ignore=shutil.ignore_patterns('__pycache__'))
            elif path.is_file():
                shutil.copy2(path, host / name)
        probe = host / 'Assets/Editor/InitializeProbe.cs'
        shutil.copy2(ROOT / 'Tools/game_templates/InitializeProbe.cs.in', probe)
        log = run(host, 'initialize', '-executeMethod', 'InitializeProbe.Run')
        if 'HCGF initialization verified' not in log.read_text(errors='replace'):
            raise RuntimeError('Editor did not complete initialization')
        record('initialize', {'status': 'Passed'})
        probe.unlink()
        probe.with_suffix('.cs.meta').unlink(missing_ok=True)
        test(host, 'reloaded')
        for target in ('WeChat', 'Douyin'):
            sdk = preflight(ROOT, target.lower())
            donor = host / 'IsolatedProjects' / sdk.name
            for part in [*SDK_INPUTS[target.lower()], 'ProjectSettings']:
                copy_sdk_input(sdk, donor, part)
        sentinel = host / 'Sources/sync-probe.txt'
        sentinel.write_text('round two')
        added = sync_all(host, ['WeChat', 'Douyin'])
        if not added['succeeded'] or len(added['results']) != 4:
            raise RuntimeError(str(added))
        sentinel.unlink()
        removed = sync_all(host)
        if not all(x.get('removed') == 1 for x in removed['results']):
            raise RuntimeError(str(removed))
        for item in sync_all(host)['results']:
            target = item['target']
            project = host / 'IsolatedProjects/Profiles' / target
            if item.get('updated') != 0:
                raise RuntimeError(str(item))
            record(target + '-sync', {'status': 'Passed', 'verified': item['verified'], 'sdk': item['sdk']})
            build = 'WebGL' if target in ('WeChat', 'Douyin') else target
            if build == 'Android' and not (UNITY.parents[3] / 'PlaybackEngines/AndroidPlayer').exists():
                report['androidBuildSupport'] = 'Missing'
                continue
            flags = ('-buildTarget', build)
            log = run(project, target + '-apply', *flags, '-quit', '-executeMethod', 'Game.Editor.PlatformSyncWindow.ApplyOnOpen')
            text = log.read_text(errors='replace')
            if 'Switched profile ->' not in text or (build == 'WebGL' and 'SDK detected=True' not in text):
                raise RuntimeError('Profile activation failed: ' + target)
            test(project, target, flags)
        report['status'] = 'Passed'
        return 0
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')


if __name__ == '__main__':
    sys.exit(main())
