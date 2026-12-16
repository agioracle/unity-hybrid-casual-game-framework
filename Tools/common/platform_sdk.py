"""Inspect isolated SDK donors and copy only selected platform inputs."""
import json
import re
import shutil
import subprocess

from common.project_files import checked

VERSION = '2022.3.62f3'
TARGETS = {'wechat': 'WeChatMiniGame', 'douyin': 'DouyinMiniGame'}

SYNC_PATHS = ['Packages/com.hcgf.framework', 'Assets/Game', 'Assets/Template', 'Assets/Settings',
              'Assets/Game.meta', 'Assets/Template.meta', 'Assets/Settings.meta', 'Assets/link.xml', 'Assets/link.xml.meta']

class Blocked(RuntimeError):
    pass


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


SDK_INPUTS = {
    'wechat': ['Assets/WX-WASM-SDK-V2', 'Assets/WebGLTemplates'],
    'douyin': ['Packages/com.bytedance.starksdk', 'Packages/com.bytedance.starksdk.unitytools', 'Assets/Editor/StarkBuilderSetting.asset'],
}


def sdk_inputs(source, target):
    """TTSDK 6.2+ bundles its own Editor tools. Do not install the retired Android plugin alongside it."""
    names = SDK_INPUTS[target]
    if target == 'douyin':
        manifest = checked(source, 'Packages/com.bytedance.starksdk/package.json')
        version = json.loads(manifest.read_text())['version']
        if re.fullmatch(r'\d+\.\d+\.\d+', version) and tuple(map(int, version.split('.'))) >= (6, 2, 0):
            return [name for name in names if name != 'Packages/com.bytedance.starksdk.unitytools']
    return names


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
