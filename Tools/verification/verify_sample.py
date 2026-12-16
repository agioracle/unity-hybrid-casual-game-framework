#!/usr/bin/env python3
"""Run the reference game in a disposable checkout, retaining evidence only."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common.platform_sdk import sdk_inputs, copy_sdk_input, preflight
from sync_profiles import platform_overlay
from common.project_files import checked, inventory
from verification.common.unity import ROOT, UNITY, VERSION, run_process
from verification.common.reports import evidence_root, asset_result, export_result, test_result
from verification.common.workspace import workspace, copy_cache

PACKAGES = {'com.hcgf.framework': 'Packages/com.hcgf.framework', 'com.hcgf.template': 'Assets/Template'}
INPUTS = ('Samples/Assets', 'Samples/Packages', 'Samples/ProjectSettings', 'Samples/Sources', *PACKAGES.values())


def check_sources(root, reference):
    sample = root / 'Samples'
    manifest = json.loads((sample / 'Packages/manifest.json').read_text())
    expected = json.loads((reference / 'Packages/manifest.json').read_text())
    expected['dependencies'].update({name: 'file:../../' + path for name, path in PACKAGES.items()})
    expected['testables'].append('com.hcgf.template')
    if manifest != expected:
        raise ValueError('Sample manifest must use the pinned dependencies and both local packages')
    lock = json.loads((sample / 'Packages/packages-lock.json').read_text())['dependencies']
    for name, version in manifest['dependencies'].items():
        if lock[name]['version'] != version:
            raise ValueError('Stale sample lock: ' + name)
    if (sample / 'ProjectSettings/ProjectVersion.txt').read_text().splitlines()[0] != 'm_EditorVersion: ' + VERSION:
        raise ValueError('Sample editor version mismatch')
    for path in ('Assets/Template', 'Packages/com.hcgf.framework', 'Assets/Editor/Creation',
                 'Assets/WX-WASM-SDK-V2', 'Packages/com.bytedance.starksdk'):
        if (sample / path).exists():
            raise ValueError('Unexpected duplicate dependency or platform input: ' + path)
    if inventory(reference, ['Assets/Packages', 'Assets/packages.config']) != inventory(sample, ['Assets/Packages', 'Assets/packages.config']):
        raise ValueError('Sample NuGet dependencies have drifted')


def stage(root, destination):
    paths = inventory(root, INPUTS)
    for name in paths:
        output = destination / name
        output.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(checked(root, name), output)
    if inventory(destination, INPUTS) != paths:
        raise ValueError('Sample inputs changed while copying')
    check_sources(destination, root)
    return destination / 'Samples'


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--target', choices=['wechat', 'douyin', 'ios'])
    cli.add_argument('--sdk-root', type=Path, default=ROOT, help='Parent of the SDK donor IsolatedProjects directory')
    cli.add_argument('--export', action='store_true', help='Build and verify a disposable local mini-game package')
    cli.add_argument('--keep-project', action='store_true')
    args = cli.parse_args()
    if args.export and args.target not in ('wechat', 'douyin'):
        cli.error('--export requires a mini-game --target')
    if args.target == 'ios':
        from verification.platforms.ios import check
        with workspace(args.keep_project) as directory:
            return check(directory, sample=True)
    logs = evidence_root(ROOT) / ('sample-' + str(time.time_ns()))
    logs.mkdir(parents=True)
    print('Evidence:', logs, flush=True)
    report = {'target': args.target or 'desktop', 'status': 'Failed', 'checks': []}
    try:
        subprocess.run([sys.executable, '-B', str(ROOT / 'Tools/verification/verify_dependencies.py')], check=True)
        with workspace(args.keep_project) as directory:
            project = stage(ROOT, directory)
            from runpy import run_path
            generate = run_path(str(ROOT / 'Sources/ConfigSource/export_configs.py'))['generate']
            if generate(project, check=True):
                raise ValueError('Stale sample configuration')
            cache_source = ROOT
            target_flags = []
            if args.target:
                donor = preflight(args.sdk_root.resolve(), args.target)
                platform = 'WeChat' if args.target == 'wechat' else 'Douyin'
                platform_overlay(project, platform, None)
                for name in [*sdk_inputs(donor, args.target), 'Assets/MiniGameVerification/Editor']:
                    copy_sdk_input(donor, project, name)
                if args.export:
                    exporter = platform + 'BatchExporter.cs'
                    shutil.copy2(ROOT / 'Tools/verification/platforms/exporters' / exporter,
                                 project / 'Assets/MiniGameVerification/Editor' / exporter)
                cache_source = donor
                target_flags = ['-buildTarget', 'WebGL']
            copy_cache(project, cache_source)
            command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), *target_flags]
            if args.target:
                log = logs / 'profile.log'
                method = 'HCGF.Editor.PlatformBuildMenu.SwitchTo' + platform + 'MiniGame'
                with (logs / 'profile.stdout').open('w') as stream:
                    code = run_process([*command, '-quit', '-executeMethod', method, '-logFile', str(log)], stream, 600)
                if code or f'Switched profile -> {platform} Mini Game (SDK detected=True)' not in log.read_text(errors='replace'):
                    raise RuntimeError('Failed to activate ' + platform)
                report['checks'].append(dict(step='WebGL profile', status='Passed'))
            for step in ('EditMode', 'PlayMode', 'Assets'):
                if (project / 'Temp/UnityLockfile').exists():
                    raise RuntimeError('Busy temporary project')
                log = logs / (step + '.log')
                xml = logs / (step + '.xml')
                flags = (['-quit', '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch']
                         if step == 'Assets' else ['-runTests', '-testPlatform', step, '-testResults', str(xml)])
                with (logs / (step + '.stdout')).open('w') as stream:
                    code = run_process([*command, '-logFile', str(log), *flags], stream, 600)
                result = asset_result(log, code) if step == 'Assets' else test_result(
                    xml, code, sdk=args.target if step == "EditMode" else None)
                report['checks'].append(dict(step=step, **result))
                print(step, result['status'], flush=True)
                if result['status'] != 'Passed':
                    raise RuntimeError('Failed sample check: ' + step)
                if step != 'Assets':
                    tests = list(ET.parse(xml).iter('test-case'))
                    names = {test.get('name') for test in tests}
                    required = ({'ConfigManifest_LoadsTablesAndLocalizationViaFrameworkServices', 'BootReferencesCompletePrefabSet'} if step == 'EditMode'
                                else {'BootScene_EndToEnd_FullHybridCasualLoop',
                                      'Home_RestartRestoresBalanceAndReleasesRuntimeAssets',
                                      'Sandbox_RestoresOnePurchaseAndSyncsWithoutChangingOfflineGame'})
                    if required - names:
                        raise RuntimeError('Missing sample tests: ' + str(required - names))
            # Roslyn's compiler and intermediate DLLs belong to the temporary workspace.
            contracts = project.parent / 'contracts'
            result = subprocess.run([sys.executable, '-B', str(ROOT / 'Tools/verification/verify_contracts.py'),
                                     '--project', str(project), '--evidence', str(contracts)])
            details = json.loads((contracts / 'report.json').read_text())
            report['checks'].append(dict(step='Contracts', **details))
            result.check_returncode()
            if args.export:
                if (project / 'Temp/UnityLockfile').exists():
                    raise RuntimeError('Busy temporary project')
                log = logs / 'export.log'
                method = f'HCGF.Verification.{platform}.{platform}BatchExporter.ExportMiniGame'
                flags = ['-quit'] if args.target == 'wechat' else []
                started = time.time()
                with (logs / 'export.stdout').open('w') as stream:
                    code = run_process([*command, '-executeMethod', method, '-logFile', str(log), *flags], stream, 1800)
                output = project.parent / 'Builds' / (platform + 'MiniGame') / (
                    'minigame' if args.target == 'wechat' else 'tt-minigame')
                result = export_result(output, log, args.target, code, started)
                result.pop('output', None)  # The workspace is disposable, only evidence remains.
                report['checks'].append(dict(step='Export', **result))
                if result['status'] != 'Passed':
                    raise RuntimeError(result['reason'])
        report['status'] = 'Passed'
    except Exception as exc:
        report['error'] = str(exc)
        raise
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')


if __name__ == '__main__':
    main()
