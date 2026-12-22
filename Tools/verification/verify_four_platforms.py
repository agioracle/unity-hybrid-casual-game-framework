#!/usr/bin/env python3
"""Exercise a trusted source ZIP through Create Game, four closed copies and Sync All."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.common.release_zip import archive_test_result, extract_project
from verification.common.reports import asset_result, digest, evidence_root
from verification.common.unity import ROOT, UNITY, run_process
from verification.common.workspace import workspace

TARGETS = ('Android', 'iOS', 'WeChat', 'Douyin')
COLLECTOR = 'Assets/AssetBundleCollectorSetting.asset'
SETTINGS = 'ProjectSettings/ProjectSettings.asset'


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def profile(project, target):
    text = (project / SETTINGS).read_text()
    expected = {
        'Android': ['AndroidTargetArchitectures: 2', 'scriptingBackend:\n    Android: 1',
                    'managedStrippingLevel:\n    Android: 2'],
        'iOS': ['iOSTargetOSVersionString: 15.0', 'managedStrippingLevel:\n    iPhone: 2'],
    }
    checks = expected.get(target, ['webGLMemorySize: 256', 'webGLThreadsSupport: 0',
                                   'webGLCompressionFormat: 2', 'webGLDataCaching: 0',
                                   'managedStrippingLevel:\n    WebGL: 3'])
    for platform in ('WeChat', 'Douyin'):
        define = 'HCGF_' + platform.upper() + '_MINIGAME'
        require((define in text) == (target == platform), target + ' wrong define: ' + define)
    for field in checks:
        require('  ' + field + '\n' in text, target + ' missing ' + field)
    preset = 'App' if target in expected else 'MiniGame'
    guid = (project / f'Assets/Settings/FrameworkSettings_{preset}.asset.meta').read_text().splitlines()[1]
    require(guid in (project / 'Assets/Game/Scenes/Boot.unity').read_text(), target + ' Boot settings')


def verify(args, directory, logs, report):
    main = extract_project(args.release_zip, directory / 'user')
    projects = {t: main / 'TargetPlatforms' / ('Isolation Probe_' + t) for t in TARGETS}
    fixtures = ROOT / 'Tools/tests/fixtures'
    os.environ['HCGF_PYTHON'] = sys.executable

    def launch(target, step, *flags):
        project = projects[target] if target else main
        require(project.is_dir() and not (project / 'Temp/UnityLockfile').exists(), 'Unavailable: ' + str(project))
        editor = args.android_unity if target == 'Android' else UNITY
        build = 'WebGL' if target in ('WeChat', 'Douyin') else target
        log = logs / (step + '.log')
        cmd = [str(editor), '-batchmode', '-nographics', '-projectPath', str(project), '-logFile', str(log)]
        if build:
            cmd.extend(['-buildTarget', build])
        with (logs / (step + '.stdout')).open('w') as output:
            code = run_process([*cmd, *flags], output, 420)
        require(code == 0, f'{step} failed ({code}), see {log}')
        return log

    def check_sync(step):
        path = logs / (step + '.json')
        shutil.copy2(main / '.hcgf/last-sync.json', path)
        data = json.loads(path.read_text())
        require(data['succeeded'] and [r['target'] for r in data['results']] == list(TARGETS), str(data))
        for row in data['results']:
            t = row['target']
            q = projects[t]
            require(Path(row['output']) == q, 'Wrong destination: ' + t)
            marker = json.loads((q / '.hcgf-profile.json').read_text())
            require(marker['target'] == t, 'Wrong marker: ' + t)
            for rel, sha in marker['managed'].items():
                require(digest(q / rel) == sha, t + ' mismatch: ' + rel)
            profile(q, t)
            require(all(digest(q / rel) == sha for rel, sha in collector.items()), t + ' collector mismatch')
            if step != 'create':
                require((q / 'Sources/local.txt').read_text() == t, 'Lost platform file: ' + t)
                shared = 'Sources/round.txt'
                require((q / shared).exists() == (main / shared).exists(), t + ' shared file')
                if (main / shared).exists():
                    require((q / shared).read_bytes() == (main / shared).read_bytes(), t + ' stale file')
            if step.startswith('idle') or step == 'after-reopen':
                require(row['updated'] == row['removed'] == 0, str(row))
            if step == 'delete':
                require(row['removed'] == 1, str(row))
        report['sync'][step] = data['results']
        print(step, 'Passed', flush=True)

    def exercise(phase):
        for target in (None, *TARGETS):
            q = projects[target] if target else main
            name = phase + '-' + (target or 'Main')
            if target:
                profile(q, target)
                log = launch(target, name + '-apply', '-quit', '-executeMethod',
                             'Game.Editor.PlatformSyncWindow.ApplyOnOpen')
                require('Switched profile -> ' + target in log.read_text(errors='replace'), name + ' activation')
            xml = logs / (name + '.xml')
            launch(target, name, '-runTests', '-testPlatform', 'PlayMode', '-testResults', str(xml))
            play = archive_test_result(xml, 0, 'PlayMode')
            log = launch(target, name + '-assets', '-quit', '-executeMethod',
                         'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch')
            assets = asset_result(log, 0)
            report['tests'][name] = dict(play=play, assets=assets)
            require(play['status'] == assets['status'] == 'Passed', name)
            if target:
                profile(q, target)
            for rel, sha in collector.items():
                require(digest(q / rel) == sha, name + ' collector drift: ' + rel)
            print(name, play['passed'], 'passed', flush=True)

    collector = {rel: digest(main / rel) for rel in (COLLECTOR, COLLECTOR + '.meta')}
    require(all(collector.values()), 'Missing shared collector or metadata')
    (main.parent / 'selection.json').write_text(json.dumps(dict(config='json', modules=[], targets=TARGETS)))
    probe = 'Assets/Editor/InitializeProbe.cs'
    shutil.copy2(fixtures / 'InitializeProbe.cs.in', main / probe)
    log = launch(None, 'wizard', '-executeMethod', 'InitializeProbe.RunArchive')
    require('HCGF initialization verified' in log.read_text(errors='replace'), 'Wizard incomplete')
    check_sync('create')
    # The temporary driver references the removed Create Game assembly. Remove only our probe and its metadata.
    for q in [main, *projects.values()]:
        require((q / probe).read_bytes() == (fixtures / 'InitializeProbe.cs.in').read_bytes(), 'Unexpected probe')
        (q / probe).unlink()
        (q / (probe + '.meta')).unlink(missing_ok=True)
    exercise('first')
    for t, q in projects.items():
        with (q / 'Sources/local.txt').open('x') as sentinel:
            sentinel.write(t)

    def cli(*args):
        subprocess.run([sys.executable, *args], cwd=main, check=True, timeout=120,
                       stdout=subprocess.DEVNULL if args[0].endswith('sync_profiles.py') else None)

    source = main / 'Sources/ConfigSource/JSON/Localization'
    for path in source.glob('*.json'):
        data = json.loads(path.read_text())
        data['entries'][0]['value'] = 'SYNC_OK_015'
        path.write_text(json.dumps(data, indent=2) + '\n')
    cli('Sources/ConfigSource/export_configs.py')
    cli('Sources/ConfigSource/export_configs.py', '--check', '--bindings')
    test = main / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
    original = test.read_text()
    require(original.count('Contains(Application.productName)') == 1, 'Missing startup assertion')
    test.write_text(original.replace('Contains(Application.productName)', 'Contains("SYNC_OK_015")'))
    shared = main / 'Sources/round.txt'
    shared.write_text('one')
    shutil.copy2(fixtures / 'SyncAllProbe.cs.in', main / 'Assets/Editor/SyncAllProbe.cs')
    log = launch(None, 'menu', '-executeMethod', 'SyncAllProbe.Run')
    require('Sync All completed' in log.read_text(errors='replace'), 'Sync All incomplete')
    check_sync('menu')
    for step in ('modify', 'delete', 'idle', 'after-reopen', 'idle-final'):
        if step == 'modify':
            shared.write_text('two')
        elif step == 'delete':
            shared.unlink()
        elif step == 'after-reopen':
            for q in projects.values():
                require((q / test.relative_to(main)).read_bytes() == test.read_bytes(), 'Stale startup assertion')
            exercise('reopen')
        cli('Tools/sync_profiles.py')
        check_sync(step)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--release-zip', type=Path, required=True)
    parser.add_argument('--android-unity', type=Path, default=UNITY)
    parser.add_argument('--keep-project', action='store_true')
    args = parser.parse_args()
    logs = evidence_root(ROOT) / ('four-platforms-' + str(time.time_ns()))
    logs.mkdir(parents=True)
    report = dict(status='Failed', archiveSha256=digest(args.release_zip), sync={}, tests={})
    try:
        with workspace(args.keep_project) as directory:
            verify(args, directory, logs, report)
            report['status'] = 'Passed'
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')
        print('Evidence:', logs)
