#!/usr/bin/env python3
"""Exercise the generated profile command with each locally provisioned SDK in a fresh project."""
import argparse
import json
import shutil
import sys
import time

from project_files import checked
from create_game import generate, project_plan
from verify_minigames import ROOT, TARGETS, UNITY, preflight, run_process, run_tests, run_exports

SDK_INPUTS = {
    'wechat': ['Assets/WX-WASM-SDK-V2', 'Assets/WebGLTemplates'],
    'douyin': ['Packages/com.bytedance.starksdk', 'Packages/com.bytedance.starksdk.unitytools', 'Assets/Editor/StarkBuilderSetting.asset'],
}


def copy_sdk_input(source, destination, name):
    """Only copy the named SDK asset or directory, never the shared Editor folder."""
    path = checked(source, name)
    target = checked(destination, name)
    meta = checked(source, name + '.meta')
    output_meta = checked(destination, name + '.meta')
    if target.exists() or output_meta.exists():
        raise ValueError('SDK input collides with shared content: ' + name)
    if name.endswith('.asset'):
        if not path.is_file() or not meta.is_file():
            raise ValueError('Missing SDK asset or metadata: ' + name)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(path, target)
    else:
        if not path.is_dir() or any(p.is_symlink() for p in path.rglob('*')):
            raise ValueError('Missing or linked SDK input: ' + name)
        shutil.copytree(path, target)
    if meta.is_file():
        shutil.copy2(meta, output_meta)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--target', choices=list(TARGETS))
    parser.add_argument('--export', action='store_true')
    args = parser.parse_args()
    base = ROOT / 'IsolatedProjects' / ('Generated-' + str(time.time_ns()))
    isolated = base / 'IsolatedProjects'
    logs = isolated / 'VerificationLogs'
    logs.mkdir(parents=True)
    print('Evidence:', logs, flush=True)
    targets = [args.target] if args.target else list(TARGETS)
    for target in targets:
        original = preflight(ROOT, target)
        platform = 'WeChat' if target == 'wechat' else 'Douyin'
        profile = project_plan('com.hcgf.generated.' + target, ['economy', 'quests'], platform)
        project = generate(isolated / TARGETS[target], profile)
        for rel in [*SDK_INPUTS[target], 'Assets/MiniGameVerification/Editor', 'Library/PackageCache']:
            copy_sdk_input(original, project, rel)
        preflight(base, target)
        log = logs / (target + '-profile.log')
        command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget', 'WebGL',
                   '-quit', '-executeMethod', 'Game.Editor.ApplyTarget.Switch', '-logFile', str(log)]
        with (logs / (target + '-profile.stdout')).open('w') as stream:
            code = run_process(command, stream, 420)
        output = log.read_text(errors='replace')
        if 'Unable to update following assemblies:' in output:
            raise RuntimeError('SDK assembly update failed: ' + str(log))
        if code or f'Switched profile -> {platform} Mini Game (SDK detected=True)' not in output:
            raise RuntimeError('Profile did not activate SDK: ' + str(log))
        if run_tests(base, [target], ['EditMode', 'PlayMode', 'Assets'], UNITY):
            return 1
        report = json.loads(max(logs.glob('run-*/report.json')).read_text())
        xml = next(row['evidence'] + '.xml' for row in report['checks'] if row['suite'] == 'EditMode')
        with open(xml) as stream:
            if platform + 'SdkEditModeTests' not in stream.read():
                raise RuntimeError('SDK-specific tests did not run')
    if args.export:
        return run_exports(base, targets, UNITY)
    return 0


if __name__ == '__main__':
    sys.exit(main())
