#!/usr/bin/env python3
"""Fail-closed sync and Unity verification for the two SDK-isolated workspaces."""
import argparse
import hashlib
import json
import math
import re
from pathlib import Path
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
VERSION = '2022.3.62f3'
UNITY = Path('/Applications/Unity/Hub/Editor') / VERSION / 'Unity.app/Contents/MacOS/Unity'
TARGETS = {'wechat': 'WeChatMiniGame', 'douyin': 'DouyinMiniGame'}
SYNC_PATHS = ['Packages/com.hcgf.framework', 'Assets/Game', 'Assets/Template', 'Assets/Settings',
              'Assets/Game.meta', 'Assets/Template.meta', 'Assets/Settings.meta', 'Assets/link.xml', 'Assets/link.xml.meta']

class Blocked(RuntimeError):
    pass


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None


def assert_no_symlinks(path, root):
    path.relative_to(root)
    for candidate in [path, *path.parents]:
        if candidate == root.parent:
            break
        if candidate.is_symlink():
            raise Blocked(f'Symlink is not an isolated copy: {candidate}')


def preflight(root, target, inspect_processes=True):
    project = root / 'IsolatedProjects' / TARGETS[target]
    assert_no_symlinks(project, root)
    if not project.is_dir():
        raise Blocked(f'Required project missing: {project}')
    version = project / 'ProjectSettings/ProjectVersion.txt'
    if not version.is_file() or f'm_EditorVersion: {VERSION}' not in version.read_text().splitlines():
        raise Blocked(f'Unity version mismatch: {project}')
    lock = project / 'Temp/UnityLockfile'
    if lock.exists() and not inspect_processes:
        raise Blocked(f'Editor lock present; never remove it: {project}')
    if inspect_processes:
        ps = subprocess.run(['ps', '-axo', 'command='], capture_output=True, text=True)
        if ps.returncode:
            raise Blocked('Cannot inspect Editor processes; run with authorized host process access.')
        # Never print process command lines: Unity Hub can put credentials in arguments.
        if any('Unity.app/Contents/MacOS/Unity' in line and str(project) in line for line in ps.stdout.splitlines()):
            raise Blocked(f'Unity is using project: {project}')
        if lock.exists():
            held = subprocess.run(['lsof', '-t', str(lock)], capture_output=True, text=True)
            if held.returncode != 1 or held.stdout.strip() or held.stderr.strip():
                raise Blocked(f'Editor lock held or ownership unknown: {project}')
            # Failed compilation can leave an unopened file. Unity owns its recovery;
            # never delete it. Both the process and open-file checks must succeed.
    wx = (project / 'Assets/WX-WASM-SDK-V2').is_dir()
    tt = (project / 'Packages/com.bytedance.starksdk').is_dir()
    if (target == 'wechat' and (not wx or tt)) or (target == 'douyin' and (not tt or wx)):
        raise Blocked(f'Missing or mixed platform SDKs: {project}')
    for relative in SYNC_PATHS:
        assert_no_symlinks(project / relative, root)
    return project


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
    if Path(relative).is_relative_to('Assets/Game') and (root / 'Samples/Classic').is_dir():
        return root / 'Samples/Classic'
    return root


def make_plan(root, targets, keep_settings=False):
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
    backup = root / 'IsolatedProjects/VerificationLogs' / ('sync-' + str(time.time_ns()))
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


def snapshot_timings(result):
    """Attach measured Editor timings without turning machine-dependent numbers into a release gate."""
    rows = []
    for output in result.findall('.//test-case/output'):
        for match in re.finditer(
            r'^snapshot_kib=(\d+) backend=(memory|file) samples=(\d+) '
            r'p50_ms=([\d.]+) p95_ms=([\d.]+) p99_ms=([\d.]+) median_bytes=(unavailable|\d+)\s*$',
            output.text or '', re.MULTILINE
        ):
            kib, backend, samples, median, p95, p99, allocated = match.groups()
            rows.append({'kib': int(kib), 'backend': backend, 'samples': int(samples),
                         'p50Ms': float(median), 'p95Ms': float(p95), 'p99Ms': float(p99),
                         'medianAllocatedBytes': None if allocated == 'unavailable' else int(allocated)})
    return rows


def test_result(path, exit_code):
    if not path.is_file():
        return {'status': 'NotRun', 'reason': 'Unity produced no result XML', 'exitCode': exit_code}
    try:
        result = ET.parse(path).getroot()
        total = int(result.attrib.get('total', '0'))
        passed = int(result.attrib.get('passed', '0'))
        failed = int(result.attrib.get('failed', '0'))
        skipped = int(result.attrib.get('skipped', '0'))
        valid = exit_code == 0 and result.tag == 'test-run' and result.attrib.get('result') == 'Passed' and total > 0 and failed == 0 and passed == total and skipped == 0
        check = {'status': 'Passed' if valid else 'Failed', 'total': total, 'passed': passed, 'failed': failed, 'skipped': skipped, 'exitCode': exit_code}
        timings = snapshot_timings(result)
        if timings:
            check['snapshotTimings'] = timings
        return check
    except (ValueError, ET.ParseError) as error:
        return {'status': 'Failed', 'reason': f'Invalid test XML: {error}', 'exitCode': exit_code}


def asset_result(path, exit_code):
    log = path.read_text(errors='replace') if path.is_file() else ''
    reports = re.findall(r'\[HCGF Validator\] Scan Report \((\d+) error\(s\), (\d+) warning\(s\)\)', log)
    if reports:
        errors, warnings = map(int, reports[-1])
        return {'status': 'Passed' if exit_code == 0 and errors == 0 else 'Failed',
                'errors': errors, 'warnings': warnings, 'exitCode': exit_code}
    if exit_code == 0 and '[HCGF Validator] All asset, save-salt, monetization, IL2CPP DI, and DI-boundary checks passed! 0 issues found.' in log:
        return {'status': 'Passed', 'errors': 0, 'warnings': 0, 'exitCode': exit_code}
    return {'status': 'NotRun', 'reason': 'No completed validator report', 'exitCode': exit_code}


def export_result(output, log_path, target, exit_code, started):
    log = log_path.read_text(errors='replace') if log_path.is_file() else ''
    marker = ('[HCGF.Export] WeChat DoExport finished with result: SUCCEED' if target == 'wechat'
              else '[HCGF.Export] Douyin BuildManager.Build finished ->')
    if exit_code != 0 or marker not in log:
        return {'status': 'Failed', 'reason': 'Exporter did not report success', 'exitCode': exit_code}
    wasm = list((output / 'wasmcode').glob('*.wasm*'))
    data = list((output / 'data-package').glob('*.bin*'))
    required = [output / 'game.js', output / 'game.json', *wasm, *data]
    if not wasm or not data or any(not p.is_file() for p in required):
        return {'status': 'Failed', 'reason': 'Required build artifacts missing', 'exitCode': exit_code}
    if any(p.stat().st_mtime < started for p in [*wasm, *data]):
        return {'status': 'Failed', 'reason': 'Stale WASM/data artifacts; cannot attribute to this export', 'exitCode': exit_code}
    return {'status': 'Passed', 'exitCode': exit_code, 'output': str(output),
            'artifacts': {p.relative_to(output).as_posix(): {'sha256': digest(p), 'bytes': p.stat().st_size} for p in required}}


def run_process(command, output, timeout_seconds):
    """Bound only the Unity process we create; never locate/kill other Editors."""
    if not math.isfinite(timeout_seconds) or timeout_seconds <= 0:
        raise ValueError('timeout_seconds must be finite and positive')
    process = subprocess.Popen(command, stdout=output, stderr=subprocess.STDOUT)
    try:
        return process.wait(timeout=timeout_seconds)
    except (subprocess.TimeoutExpired, KeyboardInterrupt):
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
        raise


def fresh_export_root(root, targets):
    """Preserve SDK workspaces and previous builds, without inheriting incremental WASM."""
    base = root / 'IsolatedProjects/VerificationLogs' / ('clean-' + str(time.time_ns()))
    base.mkdir(parents=True)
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


def run_exports(root, targets, unity, timeout_seconds=1800):
    if not unity.is_file():
        raise Blocked(f'Unity executable missing: {unity}')
    report_dir = root / 'IsolatedProjects/VerificationLogs' / ('exports-' + str(time.time_ns()))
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


def run_tests(root, targets, suites, unity, test_filter=None, timeout_seconds=1800):
    if not unity.is_file():
        raise Blocked(f'Unity executable missing: {unity}')
    report_dir = root / 'IsolatedProjects/VerificationLogs' / ('run-' + str(time.time_ns()))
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
                check = asset_result(Path(str(prefix)+'.log'), code) if suite == 'Assets' else test_result(Path(str(prefix)+'.xml'), code)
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
            if check(ROOT / 'Samples/Classic', check=True):
                raise Blocked('Classic configuration has drifted.')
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
            base = fresh_export_root(ROOT, targets) if args.fresh else ROOT
            return run_exports(base, targets, args.unity, args.timeout_seconds)
        else:
            suites = ['Assets'] if args.action == 'validate' else (['EditMode', 'PlayMode'] if args.suite == 'all' else [args.suite])
            return run_tests(ROOT, targets, suites, args.unity, args.filter, args.timeout_seconds)
        return 0
    except (Blocked, OSError, ValueError, KeyError) as error:
        print(json.dumps({'status': 'Blocked', 'reason': str(error)}), file=sys.stderr)
        return 2

if __name__ == '__main__':
    sys.exit(main())
