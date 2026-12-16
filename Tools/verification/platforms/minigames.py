#!/usr/bin/env python3
"""Fail-closed sync and Unity verification for the two SDK-isolated workspaces."""
import argparse
import json
import math
from pathlib import Path
import shutil
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from common.platform_sdk import Blocked, SYNC_PATHS, TARGETS, VERSION, assert_no_symlinks, preflight

from verification.common.unity import ROOT, UNITY, run_process
from verification.common.reports import evidence_root, digest, asset_result, export_result, test_result
from verification.common.workspace import workspace


def files_under(root, relative):
    base = root / relative
    if base.is_symlink():
        raise Blocked(f'Symlink in sync scope: {base}')
    if base.is_file():
        return {relative: digest(base)}
    result = {}
    if base.exists():
        for path in base.rglob('*'):
            assert_no_symlinks(path, root)
            if path.is_file():
                result[path.relative_to(root).as_posix()] = digest(path)
    return result


def sync_root(root, relative):
    # The platform fixtures exercise the full game, never the neutral authoring host.
    if (Path(relative).is_relative_to('Assets/Game') or
            relative in ('Assets/Game.meta', 'Assets/link.xml', 'Assets/link.xml.meta') or
            Path(relative).is_relative_to('Assets/Settings') or relative == 'Assets/Settings.meta'):
        return root / 'Samples'
    return root


def make_plan(root, targets, keep_settings=False):
    if any((root / marker).exists() for marker in ('game-profile.json', '.hcgf-profile.json', '.hcgf/initializing')):
        raise Blocked('Sample sync requires an uninitialized framework checkout.')
    projects = {t: preflight(root, t) for t in targets}
    changes = []
    for target, project in projects.items():
        for relative in SYNC_PATHS:
            base = sync_root(root, relative)
            source = files_under(base, relative)
            dest = files_under(project, relative)
            if not source and not (base / relative).exists():
                raise Blocked(f'Required sync source missing: {relative}')
            for path in sorted(source.keys() | dest.keys()):
                if keep_settings and path in ('Assets/Settings/FrameworkSettings_App.asset',
                                              'Assets/Settings/FrameworkSettings_MiniGame.asset') and path in dest:
                    continue
                if source.get(path) != dest.get(path):
                    changes.append({'target': target, 'path': path, 'before': dest.get(path), 'after': source.get(path)})
    return {'version': 1, 'root': str(root), 'targets': targets, 'changes': changes,
            **({'keepSettings': True} if keep_settings else {})}


def apply_plan(root, plan):
    if plan.get('version') != 1 or plan.get('root') != str(root):
        raise Blocked('Wrong sync plan version/root.')
    # Recompute the entire plan before any write, catching changed sources and independent target edits.
    if make_plan(root, plan['targets'], plan.get('keepSettings', False)) != plan:
        raise Blocked('Sync inputs changed since review. Create and review a new plan.')
    backup = evidence_root(root) / ('sync-' + str(time.time_ns()))
    backup.mkdir(parents=True)
    (backup / 'plan.json').write_text(json.dumps(plan, indent=2) + '\n')
    for change in plan['changes']:
        dest = root / 'IsolatedProjects' / TARGETS[change['target']] / change['path']
        if dest.exists():
            saved = backup / change['target'] / change['path']
            saved.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(dest, saved)
    for change in plan['changes']:
        dest = root / 'IsolatedProjects' / TARGETS[change['target']] / change['path']
        if change['after'] is None:
            dest.unlink()
        else:
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(sync_root(root, change['path']) / change['path'], dest)
    print(f'Applied {len(plan["changes"])} reviewed changes; backups: {backup}')


def fresh_export_root(root, targets, base):
    """Preserve SDK workspaces and previous builds, without inheriting incremental WASM."""
    shutil.copytree(root / 'Packages/com.hcgf.framework', base / 'Packages/com.hcgf.framework')
    for target in targets:
        project = preflight(root, target)
        isolated = base / 'IsolatedProjects' / TARGETS[target]
        for folder in ('Assets', 'Packages', 'ProjectSettings', 'Library/PackageCache'):
            source = project / folder
            if folder == 'Library/PackageCache' and not source.exists():
                continue
            if source.is_symlink() or any(p.is_symlink() for p in source.rglob('*')):
                raise Blocked('Refusing links in isolated build inputs: ' + folder)
            shutil.copytree(source, isolated / folder)
    return base


def run_exports(root, targets, unity, timeout_seconds=1800, *, logs=None, retain_builds=False):
    if not unity.is_file():
        raise Blocked(f'Unity executable missing: {unity}')
    report_dir = (logs or evidence_root(root)) / ('exports-' + str(time.time_ns()))
    report_dir.mkdir(parents=True)
    report = {'version': 1, 'status': 'Running', 'unity': str(unity), 'checks': []}
    report_path = report_dir / 'report.json'
    report_path.write_text(json.dumps(report, indent=2) + '\n')
    for target in targets:
        check = {'target': target, 'suite': 'Export'}
        try:
            project = preflight(root, target)
            platform = 'WeChat' if target == 'wechat' else 'Douyin'
            exporter = project / f'Assets/MiniGameVerification/Editor/{platform}BatchExporter.cs'
            if not exporter.is_file():
                raise Blocked(f'Platform exporter missing: {exporter}')
            output = root / 'IsolatedProjects/Builds' / TARGETS[target] / ('minigame' if target == 'wechat' else 'tt-minigame')
            assert_no_symlinks(output, root)
            source = {path: sha for relative in SYNC_PATHS for path, sha in files_under(project, relative).items()}
            (report_dir / f'{target}-sources.json').write_text(json.dumps(source, indent=2) + '\n')
            log = report_dir / f'{target}.log'
            command = [str(unity), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget', 'WebGL', '-executeMethod',
                       f'HCGF.Verification.{platform}.{platform}BatchExporter.ExportMiniGame', '-logFile', str(log)]
            if target == 'wechat':
                command.append('-quit') # Douyin exporter is async and exits after its own completion.
            print(f'Exporting {target}; evidence: {log}', flush=True)
            started = time.time()
            with (report_dir / f'{target}.stdout.log').open('w') as stdout:
                code = run_process(command, stdout, timeout_seconds)
            check.update(export_result(output, log, target, code, started), exporterSha256=digest(exporter), evidence=str(log))
            if retain_builds and output.parent.exists():
                destination = report_dir / 'Builds' / TARGETS[target]
                destination.parent.mkdir(exist_ok=True)
                shutil.move(str(output.parent), destination)
                if 'output' in check:
                    check['output'] = str(destination / output.name)
            elif logs is not None:
                check.pop('output', None)
        except KeyboardInterrupt:
            check.update(status='Interrupted', reason='Cancelled by operator')
        except subprocess.TimeoutExpired:
            check.update(status='Failed', reason='Unity process timed out', timeoutSeconds=timeout_seconds)
        except (Blocked, OSError, ValueError) as error:
            check.update(status='Blocked', reason=str(error))
        report['checks'].append(check)
        report_path.write_text(json.dumps(report, indent=2) + '\n')
        print(json.dumps(check), flush=True)
        if check['status'] == 'Interrupted':
            break
    report['status'] = 'Passed' if report['checks'] and all(c['status'] == 'Passed' for c in report['checks']) else 'Failed'
    report_path.write_text(json.dumps(report, indent=2) + '\n')
    print(f'Report: {report_path}', flush=True)
    return 0 if report['status'] == 'Passed' else 1


def run_tests(root, targets, suites, unity, test_filter=None, timeout_seconds=1800, *, logs=None):
    if not unity.is_file():
        raise Blocked(f'Unity executable missing: {unity}')
    report_dir = (logs or evidence_root(root)) / ('run-' + str(time.time_ns()))
    report_dir.mkdir(parents=True)
    report = {'version': 1, 'status': 'NotRun', 'unity': str(unity), 'checks': []}
    report_path = report_dir / 'report.json'
    report_path.write_text(json.dumps(report, indent=2) + '\n')
    for target in targets:
        for suite in suites:
            prefix = report_dir / f'{target}-{suite}'
            try:
                project = preflight(root, target)
                command = [str(unity), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget', 'WebGL', '-runTests',
                           '-testPlatform', suite, '-testResults', str(prefix)+'.xml', '-logFile', str(prefix)+'.log']
                if suite == 'Assets':
                    command = [str(unity), '-batchmode', '-nographics', '-quit', '-projectPath', str(project), '-buildTarget', 'WebGL',
                               '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch',
                               '-logFile', str(prefix)+'.log']
                if test_filter:
                    command += ['-testFilter', test_filter]
                print(f'Running {target} {suite}; evidence: {prefix}', flush=True)
                # Unity itself also holds the project lock. Never kill another Editor or clear its lock.
                with open(str(prefix)+'.stdout.log', 'w') as output:
                    code = run_process(command, output, timeout_seconds)
                check = asset_result(Path(str(prefix)+'.log'), code) if suite == 'Assets' else test_result(
                    Path(str(prefix)+'.xml'), code, sdk=target if suite == 'EditMode' and not test_filter else None)
            except KeyboardInterrupt:
                check = {'status': 'Interrupted', 'reason': 'Cancelled by operator'}
            except subprocess.TimeoutExpired:
                check = {'status': 'Failed', 'reason': 'Unity process timed out', 'timeoutSeconds': timeout_seconds}
            except (Blocked, OSError, ValueError) as error:
                check = {'status': 'Blocked', 'reason': str(error)}
            check.update(target=target, suite=suite, filter=test_filter, evidence=str(prefix))
            report['checks'].append(check)
            report['status'] = 'Running'
            report_path.write_text(json.dumps(report, indent=2) + '\n')
            print(json.dumps(check), flush=True)
            if check['status'] == 'Interrupted':
                break
        if report['checks'] and report['checks'][-1]['status'] == 'Interrupted':
            break
    report['status'] = 'Passed' if report['checks'] and all(c['status'] == 'Passed' for c in report['checks']) else 'Failed'
    report_path.write_text(json.dumps(report, indent=2) + '\n')
    print(f'Report: {report_path}', flush=True)
    return 0 if report['status'] == 'Passed' else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=['check', 'plan-sync', 'apply-sync', 'test', 'validate', 'export'])
    parser.add_argument('--target', choices=['all', *TARGETS], default='all')
    parser.add_argument('--plan', type=Path)
    parser.add_argument('--keep-settings', action='store_true', help='Preserve existing isolated SDK settings and salts when planning sync.')
    parser.add_argument('--fresh', action='store_true', help='Export in new isolated directories without incremental build artifacts.')
    parser.add_argument('--suite', choices=['all', 'EditMode', 'PlayMode'], default='all')
    parser.add_argument('--filter')
    parser.add_argument('--timeout-seconds', type=float, default=1800, help='Positive per-Unity-process deadline (default: 1800)')
    parser.add_argument('--unity', type=Path, default=UNITY)
    args = parser.parse_args()
    if not math.isfinite(args.timeout_seconds) or args.timeout_seconds <= 0:
        parser.error('--timeout-seconds must be finite and positive')
    targets = list(TARGETS) if args.target == 'all' else [args.target]
    try:
        if args.action in ('test', 'validate', 'export'):
            import runpy
            check = runpy.run_path(str(ROOT / 'Sources/ConfigSource/export_configs.py'))['generate']
            if check(ROOT / 'Samples', check=True):
                raise Blocked('Sample configuration has drifted.')
            generated = subprocess.run([sys.executable, str(ROOT / 'Sources/ConfigSource/export_configs.py'), '--check'], capture_output=True, text=True)
            if generated.returncode:
                raise Blocked('Generated configs are invalid or have drifted. Run Sources/ConfigSource/export_configs.py --check for details.')
        if args.action == 'check':
            for t in targets:
                print(f'Passed preflight: {preflight(ROOT, t)}')
        elif args.action == 'plan-sync':
            plan = make_plan(ROOT, targets, args.keep_settings)
            if args.plan:
                args.plan.write_text(json.dumps(plan, indent=2) + '\n')
            print(json.dumps(plan, indent=2))
        elif args.action == 'apply-sync':
            if not args.plan:
                parser.error('--plan is required for apply-sync')
            apply_plan(ROOT, json.loads(args.plan.read_text()))
        elif args.action == 'export':
            if args.fresh:
                with workspace() as base:
                    fresh_export_root(ROOT, targets, base)
                    return run_exports(base, targets, args.unity, args.timeout_seconds,
                                       logs=evidence_root(ROOT), retain_builds=True)
            return run_exports(ROOT, targets, args.unity, args.timeout_seconds)
        else:
            suites = ['Assets'] if args.action == 'validate' else (['EditMode', 'PlayMode'] if args.suite == 'all' else [args.suite])
            return run_tests(ROOT, targets, suites, args.unity, args.filter, args.timeout_seconds)
        return 0
    except (Blocked, OSError, ValueError, KeyError) as error:
        print(json.dumps({'status': 'Blocked', 'reason': str(error)}), file=sys.stderr)
        return 2

if __name__ == '__main__':
    sys.exit(main())
