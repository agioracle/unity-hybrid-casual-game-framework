#!/usr/bin/env python3
"""Preview or apply additive module changes to a Create Game main project."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile
import time
import uuid

sys.dont_write_bytecode = True
from common.project_files import checked, commit, restore
from creation.game_plan import (ROOT, CATALOG, dependency_labels, selected_kit_file,
                                module_source, project_plan, require_current_profile)
from creation.generator import GAME, EDITOR, VALIDATION_META, module_scripts

PROFILE = 'game-profile.json'
PENDING = '.hcgf/adding-modules'
KITS = 'Assets/Template/Modules'
ASSEMBLIES = ('Bootstrap/Game.Bootstrap', 'Features/Game.Features', 'Tests/PlayMode/Game.Tests.PlayMode')


def encode(value):
    return (json.dumps(value, indent=2) + '\n').encode()


def check_main(root):
    if (checked(root, '.hcgf-profile.json').exists() or checked(root, '.hcgf/initializing').exists()
            or not checked(root, PROFILE).is_file()):
        raise ValueError('Select an initialized main game, never a platform copy.')


def additions(old, requested):
    require_current_profile(old)
    if old['platform'] != 'Shared':
        raise ValueError('Expected a Shared main project.')

    def resolve(keys):
        return project_plan(old['gameId'], keys, 'Shared', old['configSource'], old['displayName'], old['generatorVersion'])

    if resolve(old['requestedModules']) != old:
        raise ValueError('Profile differs from the generator. Check the framework version and game-profile.json.')
    if not requested or set(requested) & set(old['resolvedModules']):
        raise ValueError('Select only modules that are not installed.')
    return resolve(old['requestedModules'] + requested)


def kit_inputs(root, old, new):
    source = module_source()
    seed = json.loads((ROOT / 'Tools/creation/host-seed.json').read_text())

    def selected(profile):
        names = set()
        for kit in profile['kits']:
            folder = Path(KITS) / kit
            prefix = folder.as_posix() + '/'
            names.update(name for name in seed if name.startswith(prefix) and selected_kit_file(profile, name))
            names.update(path.as_posix() + '.meta' for path in [folder, *folder.parents] if len(path.parts) > 1)
        return names

    # Permanent entitlements can precede the parent ads kit.
    installed = selected(old)
    for name in sorted(installed):
        if not checked(root, name).is_file():
            raise ValueError('Missing installed kit file: ' + name)
    for name in sorted(selected(new) - installed):
        data = checked(source, name).read_bytes()
        if hashlib.sha256(data).hexdigest() != seed[name]:
            raise ValueError('Modified kit source: ' + name)
        yield name, data


def verify_guids(root, files):
    incoming = {}
    for name, data in files.items():
        if name.endswith('.meta'):
            guid = re.search(rb'^guid: (\w+)', data, re.M)[1]
            if guid in incoming:
                raise ValueError('Duplicate incoming GUID: ' + name)
            incoming[guid] = name
    if incoming:
        for folder in ('Assets', 'Packages'):
            for meta in checked(root, folder).rglob('*.meta'):
                with meta.open('rb') as stream:
                    match = re.search(rb'^guid: (\w+)', stream.read(256), re.M)
                if match and match[1] in incoming:
                    raise ValueError(f"GUID collision: {incoming[match[1]]} and {meta}")


def plan(root, requested):
    check_main(root)
    raw = (root / PROFILE).read_bytes()
    old = json.loads(raw)
    new = additions(old, requested)
    files, before = {}, {}

    def change(name, data, original=None):
        name = Path(name).as_posix()
        path = checked(root, name)
        if original is None and path.exists():
            raise ValueError('Existing file collision: ' + name)
        if original != data:
            files[name] = data
            before[name] = None if original is None else hashlib.sha256(original).hexdigest()

    for name, data in kit_inputs(root, old, new):
        if name in ('Assets/Template.meta', KITS + '.meta') and checked(root, name).is_file():
            continue
        change(name, data)

    scope = checked(root, GAME / 'Bootstrap/GameLifetimeScope.cs').read_text()
    if not re.search(r'^\s*InstallSelection\s*\(\s*builder\s*\)\s*;', scope, re.M):
        raise ValueError('Restore InstallSelection(builder) in GameLifetimeScope.cs before adding modules.')
    previous = module_scripts(old)
    if new['simulations'] != old['simulations']:
        guard = EDITOR / 'Validation/DevelopmentAdapterGuard.cs'
        if guard in previous and (not checked(root, guard).is_file()
                                  or (root / guard).read_text() != previous[guard]):
            raise ValueError('Restore the development build guard before adding simulated services.')
    for rel, text in module_scripts(new).items():
        if rel in previous:
            if text == previous[rel]:
                continue
            original = checked(root, rel).read_bytes()
            if original.decode().replace('\r\n', '\n') != previous[rel]:
                raise ValueError('Custom script requires manual merge: ' + str(rel))
            change(rel, text.encode(), original)
        else:
            change(rel, text.encode())
            guid = uuid.uuid5(uuid.NAMESPACE_URL, 'hcgf/' + rel.as_posix()).hex
            change(str(rel) + '.meta', f'fileFormatVersion: 2\nguid: {guid}\n'.encode())
    validation = EDITOR / 'Validation.meta'
    if new['simulations'] and not checked(root, validation).exists():
        change(validation, VALIDATION_META.encode())

    extra = set(new['directAssemblies']) - set(old['directAssemblies'])
    for assembly in ASSEMBLIES:
        rel = GAME / (assembly + '.asmdef')
        original = checked(root, rel).read_bytes()
        spec = json.loads(original)
        if spec['name'] != rel.stem or not isinstance(spec['references'], list):
            raise ValueError('Unexpected assembly: ' + str(rel))
        missing = extra - set(spec['references'])
        if missing:
            # upgrade_game compares generated files byte-for-byte. Keep Create
            # Game's canonical order unless the game has its own ordering.
            refs = spec['references']
            if refs == sorted(refs):
                spec['references'] = sorted(refs + list(missing))
            else:
                refs.extend(sorted(missing))
            change(rel, encode(spec), original)

    change(PROFILE, encode(new), raw)
    verify_guids(root, files)
    digest = hashlib.sha256(str(root).encode())
    # A changed catalog can alter the reviewed labels without changing any generated bytes.
    digest.update(hashlib.sha256(CATALOG.read_bytes()).digest())
    for name in sorted(files):
        digest.update(encode([name, before[name], hashlib.sha256(files[name]).hexdigest()]))
    report = dict(added=sorted(set(new['resolvedModules']) - set(old['resolvedModules'])),
                  dependencies=dependency_labels(new, old['resolvedModules']), simulations=new['simulations'],
                  created=sorted(k for k in files if before[k] is None),
                  updated=sorted(k for k in files if before[k] is not None), token=digest.hexdigest())
    return report, files, before


def clean_rollback(root, pending):
    if not (pending / 'files/rolled-back.json').is_file():
        return
    for name in json.loads((pending / 'folders.json').read_bytes()):
        folder = checked(root, name)
        if folder.is_dir() and not any(folder.iterdir()):
            folder.rmdir()


def manage(root, requested, token=None, recover=False):
    root = Path(root).resolve(strict=True)
    check_main(root)
    pending = checked(root, PENDING)
    transaction = pending / 'files'
    if recover:
        if not pending.is_dir():
            raise ValueError('No interrupted module installation.')
        if (transaction / 'journal.json').is_file():
            restore(root, transaction)
        clean_rollback(root, pending)
        pending.rename(pending.with_name('recovered-modules-' + str(time.time_ns())))
        return {'recovered': True}
    if pending.exists():
        raise ValueError('Installation pending. Close Unity and run Tools/manage_modules.py --recover.')
    if token is None:
        return plan(root, requested)[0]
    pending.mkdir(parents=True)
    backup = pending.with_name('modules-' + str(time.time_ns()))
    try:
        report, files, before = plan(root, requested)
        if token != report['token']:
            raise ValueError('Inputs changed. Preview again.')
        with tempfile.TemporaryDirectory(dir=pending) as temp:
            stage = Path(temp)
            for name, data in files.items():
                path = checked(stage, name)
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
            # Unity imports empty folders and assigns GUIDs, so remove newly made
            # directories on rollback as well as restoring file contents.
            folders = {parent.as_posix() for name in files for parent in Path(name).parents
                       if parent.parts and not checked(root, parent).exists()}
            (pending / 'folders.json').write_bytes(encode(sorted(folders, reverse=True)))
            commit(root, stage, transaction, before, PROFILE)
        return dict(report, backup=str(backup))
    finally:
        if not (transaction / 'journal.json').exists():
            clean_rollback(root, pending)
            pending.rename(backup)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--project', type=Path, default=ROOT)
    parser.add_argument('--add', action='append', default=[])
    parser.add_argument('--apply', metavar='PREVIEW_TOKEN')
    parser.add_argument('--recover', action='store_true')
    parser.add_argument('--editor', action='store_true', help=argparse.SUPPRESS)
    args = parser.parse_args()
    try:
        if args.editor:
            if args.project != ROOT or args.recover:
                raise ValueError('Editor mode is only for the active game.')
            request = json.loads(os.environ['HCGF_REQUEST'])
            args.add, args.apply = request['modules'], request.get('token') or None
        elif (args.project / 'Temp/UnityLockfile').exists():
            raise ValueError('Close the main Editor before using the CLI.')
        print(json.dumps(manage(args.project, args.add, args.apply, args.recover)))
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.error(str(error))
