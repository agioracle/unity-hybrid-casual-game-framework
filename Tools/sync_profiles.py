#!/usr/bin/env python3
"""Synchronize every selected platform independently from the main project."""
import argparse
import hashlib
import json
import re
from pathlib import Path
import shutil
import sys
import tempfile
import time

sys.dont_write_bytecode = True
from creation.game_plan import game_name
from creation.generator import ROOT, TARGETS, prepare_platform, publish
from common.player_settings import SETTINGS
from common.project_files import atomic_copy, checked, commit, inventory, restore, sha
from common.platform_sdk import Blocked, sdk_inputs, copy_sdk_input, preflight

LEGACY = 'IsolatedProjects/Profiles'
MARKER = '.hcgf-profile.json'
SELECTION = 'game-platforms.json'
SHARED = ('Assets', 'Packages', 'ProjectSettings', 'Sources', 'Tools', 'game-profile.json', SELECTION,
          '.gitignore', 'LICENSE', 'README.md', 'README.zh-CN.md')
# Only the framework's own maintenance inputs stay on the authoring machine.
# Game-specific tools, including custom verification scripts, still synchronize.
HOST_TOOLS = {
    'creation', 'common', 'verification', 'tests', 'reference_backend',
    'create_game.py', 'sync_profiles.py', 'upgrade_game.py', 'manage_modules.py',
}
SDK_PATHS = ('Assets/WX-WASM-SDK-V2', 'Packages/com.bytedance.starksdk',
             'Packages/com.bytedance.starksdk.unitytools')
COLLECTOR = 'Assets/AssetBundleCollectorSetting.asset'
STARK_SETTINGS = 'Assets/Editor/StarkBuilderSetting.asset'
SDK_LOCAL = (*SDK_PATHS, STARK_SETTINGS, STARK_SETTINGS + '.meta')
DONORS = {'WeChat': 'WeChatMiniGame', 'Douyin': 'DouyinMiniGame'}
SDK_PACKAGES = {'com.qq.weixin.minigame': 'WeChat', 'com.bytedance.ttsdk': 'Douyin',
                'com.bytedance.starksdk': 'Douyin', 'com.bytedance.starksdk.unitytools': 'Douyin'}


def check_closed(project):
    if (project / 'Temp/UnityLockfile').exists() or (project / 'Temp/UnityLockfile').is_symlink():
        raise ValueError('Close the platform Editor before synchronizing: ' + str(project))


def check_sdks(project, target):
    for path in SDK_LOCAL:
        owner = 'WeChat' if path == 'Assets/WX-WASM-SDK-V2' else 'Douyin'
        if checked(project, path).exists() and owner != target:
            raise ValueError('Unexpected SDK for ' + target + ': ' + path)
    manifest = checked(project, 'Packages/manifest.json')
    if manifest.is_file():
        for key in json.loads(manifest.read_text())['dependencies']:
            if key in SDK_PACKAGES and SDK_PACKAGES[key] != target:
                raise ValueError('Unexpected package for ' + target + ': ' + key)


def legacy_empty_collectors(stage, project, old):
    """Leave independently generated, identical empty 2.3.18 collectors unowned, including their GUIDs."""
    meta = COLLECTOR + '.meta'
    if COLLECTOR in old or meta in old:
        return False
    paths = [checked(folder, name) for folder in (stage, project) for name in (COLLECTOR, meta)]
    if not all(path.is_file() for path in paths) or sha(paths[1]) == sha(paths[3]):
        return False
    # Exact Unity defaults only. Never ignore custom importer data, package rules or unrelated conflicts.
    for asset, importer in (paths[:2], paths[2:]):
        normalized = '\n'.join(line.rstrip() for line in asset.read_text().splitlines()) + '\n'
        if hashlib.sha256(normalized.encode()).hexdigest() != '2e1a48ebef9ce8712fc18c63519ae740ba17c08f6b5eb382789a4b8404af2293':
            return False
        if not re.fullmatch(r'fileFormatVersion: 2\nguid: [0-9a-f]{32}\nNativeFormatImporter:\n'
                            r'  externalObjects: \{\}\n  mainObjectFileID: 11400000\n'
                            r'  userData: *\n  assetBundleName: *\n  assetBundleVariant: *\n', importer.read_text()):
            return False
    return True


def platform_overlay(stage, target, existing):
    prepare_platform(stage, target, checked(existing, SETTINGS) if existing else None)
    if target not in DONORS:
        return
    if existing is None:
        return
    # A manually installed SDK may be a UPM dependency rather than an embedded folder.
    for filename in ('Packages/manifest.json', 'Packages/packages-lock.json'):
        local = checked(existing, filename)
        if not local.is_file():
            continue
        entries = {k: v for k, v in json.loads(local.read_text())['dependencies'].items()
                   if SDK_PACKAGES.get(k) == target}
        if entries:
            output = stage / filename
            document = json.loads(output.read_text())
            document['dependencies'].update(entries)
            output.write_text(json.dumps(document, indent=2) + '\n')


def provision(root, stage, target):
    if target not in DONORS or not (root / 'IsolatedProjects' / DONORS[target]).is_dir():
        return
    source = preflight(root, target.lower())
    for name in sdk_inputs(source, target.lower()):
        copy_sdk_input(source, stage, name)


def target_path(profile, target):
    return Path('TargetPlatforms') / (game_name(profile['displayName']) + '_' + target)


def sync(target, root=ROOT, recover=False):
    if target not in TARGETS or checked(root, MARKER).exists():
        raise ValueError('Run synchronization from the main project.')
    if (root / '.hcgf/initializing').exists():
        raise ValueError('Finish initialization before synchronizing.')
    if checked(root, '.hcgf/adding-modules').exists():
        raise ValueError('Module installation is incomplete.')
    check_sdks(root, 'main')
    profile = json.loads(checked(root, 'game-profile.json').read_text())
    destination = checked(root, target_path(profile, target))
    legacy = checked(root, LEGACY)
    previous_project = checked(legacy, target)
    journal = '.' + target + '-sync'
    migrating = previous_project.exists() or checked(legacy, journal).exists()
    if migrating and (destination.exists() or checked(destination.parent, journal).exists()):
        raise ValueError('Both old and new platform paths exist. Resolve the conflict before syncing: ' + target)
    project = previous_project if migrating else destination
    parent = project.parent
    pending = checked(parent, journal)
    check_closed(project)
    if recover:
        if not pending.is_dir():
            raise ValueError('No interrupted sync.')
        if (pending / 'journal.json').exists():
            restore(project, pending)
        pending.rename(parent / ('.recovered-' + str(time.time_ns())))
        return {'output': str(project), 'action': 'Recovered'}
    if pending.exists():
        raise ValueError('Sync pending. Close Unity and run Tools/sync_profiles.py --recover ' + target + '.')
    first = not project.exists()
    old = {}
    if not first:
        check_sdks(project, target)
        marker = checked(project, MARKER)
        if not marker.is_file():
            raise ValueError('Refusing an unmanaged directory: ' + str(project))
        previous = json.loads(marker.read_text())
        if previous.get('target') != target or previous.get('version') != 1:
            raise ValueError('Wrong platform or unsupported sync manifest')
        old = previous['managed']
        for name in old:
            if Path(name).parts[0] not in SHARED or any(Path(name).is_relative_to(f) for f in SDK_LOCAL):
                raise ValueError('Invalid managed path: ' + name)
            checked(project, name)

    destination.parent.mkdir(parents=True, exist_ok=True)
    if migrating:
        if json.loads(checked(project, 'game-profile.json').read_text())['gameId'] != profile['gameId']:
            raise ValueError('Legacy platform project belongs to a different game.')
        check_closed(project)
        publish(project, destination)
        project = destination
        parent = project.parent
        pending = checked(parent, journal)

    with tempfile.TemporaryDirectory(dir=parent, prefix='.profile-') as tmp:
        stage = Path(tmp) / target
        shared = [name for name in SHARED if name != 'Tools']
        tools = checked(root, 'Tools')
        if tools.is_dir():
            shared.extend(path.relative_to(root) for path in tools.iterdir()
                          if path.name not in HOST_TOOLS and path.name != '__pycache__')
        source = inventory(root, shared)
        for name in source:
            path = stage / name
            path.parent.mkdir(exist_ok=True, parents=True)
            shutil.copy2(root / name, path)
        if source != inventory(stage, SHARED):
            raise ValueError('Source changed during staging. Sync again.')
        platform_overlay(stage, target, None if first else project)
        managed = inventory(stage, SHARED)
        if not first and legacy_empty_collectors(stage, project, old):
            del managed[COLLECTOR], managed[COLLECTOR + '.meta']
        state = dict(version=1, target=target, managed=managed)
        (stage / MARKER).write_text(json.dumps(state, sort_keys=True, indent=2) + '\n')
        backup = None
        changed = {}
        removed = 0
        if first:
            provision(root, stage, target)
            check_sdks(stage, target)
            publish(stage, project)
        else:
            for name in old.keys() | managed.keys():
                current = sha(checked(project, name))
                if current == managed.get(name):
                    continue
                if name in (COLLECTOR, COLLECTOR + '.meta') and current is not None and current != old.get(name):
                    raise ValueError('YooAsset collector conflicts with platform-local file: ' + name)
                if current is not None and name not in old:
                    raise ValueError('New shared file conflicts with platform-local file: ' + name)
                changed[name] = current
                removed += name not in managed
            if changed or old != managed:
                check_closed(project)
                changed[MARKER] = sha(project / MARKER)
                commit(project, stage, pending, changed, MARKER)
                backup = parent / ('.' + target + '-backup-' + str(time.time_ns()))
                pending.rename(backup)
        if inventory(project, managed.keys()) != managed:
            raise ValueError('Final content verification failed: ' + target)
        return dict(action='Created' if first else 'Synchronized', output=str(project),
                    verified=len(managed), updated=len(managed) if first else len(changed) - int(MARKER in changed),
                    removed=removed, backup=str(backup) if backup else '',
                    sdk=any((project / path).exists() for path in SDK_PATHS) or
                        any(SDK_PACKAGES.get(k) == target for k in json.loads(
                            (project / 'Packages/manifest.json').read_text())['dependencies']))


def selection(targets):
    if not isinstance(targets, (list, tuple)) or any(target not in TARGETS for target in targets):
        raise ValueError('Unknown platform selection')
    return [name for name in TARGETS if name in targets]


def store_json(path, document):
    with tempfile.TemporaryDirectory(dir=path.parent, prefix='.hcgf-json-') as tmp:
        src = Path(tmp) / 'data.json'
        src.write_text(json.dumps(document, indent=2) + '\n')
        atomic_copy(src, path)


def sync_all(root=ROOT, add=()):
    if checked(root, MARKER).exists() or not checked(root, 'game-profile.json').is_file():
        raise ValueError('Initialize the main project before syncing.')
    if checked(root, '.hcgf/initializing').exists():
        raise ValueError('Initialization is incomplete.')
    if checked(root, '.hcgf/adding-modules').exists():
        raise ValueError('Module installation is incomplete.')
    preferences = checked(root, SELECTION)
    saved = selection(json.loads(preferences.read_text())['targets']) if preferences.exists() else []
    profile = json.loads(checked(root, 'game-profile.json').read_text())
    existing = [name for name in TARGETS
                if (root / target_path(profile, name) / MARKER).is_file()
                or (root / LEGACY / name / MARKER).is_file()]
    targets = selection(saved + existing + selection(add))
    if targets != saved:
        store_json(preferences, {'targets': targets})
    results = []
    for target in targets:
        try:
            results.append(dict(target=target, **sync(target, root)))
        except (Blocked, OSError, ValueError, KeyError, RuntimeError) as failure:
            results.append(dict(target=target, action='Failed', error=str(failure)))
    report = dict(results=results, succeeded=all(r['action'] != 'Failed' for r in results))
    local = checked(root, '.hcgf')
    local.mkdir(exist_ok=True)
    store_json(local / 'last-sync.json', report)
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--add', action='append', default=[], choices=TARGETS)
    parser.add_argument('--recover', choices=TARGETS)
    args = parser.parse_args()
    try:
        if args.recover:
            print(json.dumps(sync(args.recover, recover=True)))
        else:
            result = sync_all(add=args.add)
            print(json.dumps(result))
            if not result['succeeded']:
                raise SystemExit(1)
    except (OSError, KeyError, ValueError, Blocked) as error:
        parser.error(str(error))
