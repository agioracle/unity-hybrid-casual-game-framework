#!/usr/bin/env python3
"""One-time current-project initialization. Only known host files may be replaced."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time

sys.dont_write_bytecode = True
from creation.game_plan import dependency_labels
from creation.generator import ROOT, GAME, SOURCE, preview, project_plan, write_game
from sync_profiles import SELECTION, selection, sync_all
from common.project_files import checked, commit, inventory, restore, sha

MARKER = 'game-profile.json'
BASELINE = ROOT / 'Tools/creation/host-seed.json'
BACKUPS = ROOT / '.hcgf'
SEED = [GAME, 'Assets/Editor', 'Assets/Editor.meta', 'Assets/Template', 'Assets/Template.meta', SOURCE / 'JSON',
        SOURCE / 'registration.enabled', 'Assets/Settings/FrameworkSettings_App.asset',
        'Assets/Settings/FrameworkSettings_MiniGame.asset']


def pristine():
    if checked(ROOT, SELECTION).exists() or checked(ROOT, MARKER).exists() or checked(ROOT, '.hcgf-profile.json').exists():
        raise ValueError('Already initialized or isolated. Work in the main project.')
    if checked(ROOT, '.hcgf/initializing').exists():
        raise ValueError('Initialization pending. Close Unity and run python3 Tools/create_game.py --recover.')
    expected = json.loads(BASELINE.read_text())
    for rel, digest in expected.items():
        if sha(checked(ROOT, rel)) != digest:
            raise ValueError('Modified starter file. Preserve and merge it before initializing: ' + rel)
    return expected


def plan_current(profile, targets):
    pristine()
    info = preview(profile, ROOT, current=True)
    info['targets'] = targets
    info['token'] += sha(BASELINE) + ','.join(targets)
    return info


def initialize(profile, targets, token, editor=False):
    if not token or token != plan_current(profile, targets)['token']:
        raise ValueError('Inputs changed. Preview again.')
    seed = pristine()
    BACKUPS.mkdir(exist_ok=True)
    pending = BACKUPS / 'initializing'
    pending.mkdir()
    try:
        with tempfile.TemporaryDirectory(dir=BACKUPS) as temp:
            stage = Path(temp)
            write_game(stage, profile)
            managed = inventory(stage, SEED)
            if profile['configSource'] == 'excel':
                managed.update(inventory(stage, [SOURCE / 'Luban/Excels']))
            # Missing optional files disappear only when their original hashes match.
            changes = {}
            for rel in seed.keys() | managed.keys():
                path = checked(ROOT, rel)
                before = sha(path)
                if rel in seed and before != seed[rel]:
                    raise ValueError('Starter changed: ' + rel)
                if before is not None and rel not in seed:
                    if before != managed[rel]:
                        raise ValueError('Existing file collision: ' + rel)
                    continue
                if before != managed.get(rel):
                    changes[rel] = before
            # Preserve only verified kit inputs, never custom files under Assets/Template.
            for rel, digest in seed.items():
                if rel != 'Assets/Template.meta' and not rel.startswith('Assets/Template/Modules'):
                    continue
                cached = 'Tools/creation/offline/' + rel
                dest = stage / cached
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(checked(ROOT, rel), dest)
                if sha(dest) != digest:
                    raise ValueError('Kit changed during initialization: ' + rel)
                changes[cached] = None
            if not editor:
                settings = 'ProjectSettings/ProjectSettings.asset'
                changes[settings] = sha(ROOT / settings)
            if token != preview(profile, ROOT, current=True)['token'] + sha(BASELINE) + ','.join(targets):
                raise ValueError('Inputs changed during initialization.')
            (stage / SELECTION).write_text(json.dumps({'targets': targets}, indent=2) + '\n')
            changes[SELECTION] = None
            changes[MARKER] = None
            commit(ROOT, stage, pending / 'files', changes, MARKER)
    finally:
        if not (pending / 'files/journal.json').exists():
            pending.rename(BACKUPS / ('init-' + str(time.time_ns())))


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--editor', action='store_true')
    cli.add_argument('--preview', action='store_true')
    cli.add_argument('--resolve', action='store_true')
    cli.add_argument('--recover', action='store_true')
    cli.add_argument('--id')
    cli.add_argument('--name')
    cli.add_argument('--config', default='json')
    cli.add_argument('--platform', action='append', default=[])
    cli.add_argument('--module', action='append', default=[])
    args = cli.parse_args()
    try:
        if not args.editor and (ROOT / 'Temp/UnityLockfile').exists():
            raise ValueError('Close Unity before using the initialization CLI.')
        if args.recover:
            if args.editor:
                raise ValueError('Close Unity before recovery.')
            pending = checked(ROOT, '.hcgf/initializing')
            if (pending / 'files/journal.json').is_file():
                restore(ROOT, pending / 'files')
            pending.rename(BACKUPS / ('recovered-' + str(time.time_ns())))
            return
        request = json.loads(os.environ['HCGF_REQUEST']) if args.editor else vars(args)
        targets = selection(request.get('targets', []) if args.editor else args.platform)
        if not request['id']:
            raise ValueError('Provide a permanent game ID.')
        profile = project_plan(request['id'], request['modules'] if args.editor else args.module,
                               'Shared', request['config'], request['name'] or ROOT.name)
        display = plan_current(profile, targets) if args.preview and not args.resolve else profile.copy()
        display['dependencies'] = dependency_labels(profile)
        if args.resolve or args.preview:
            print(json.dumps(display))
        else:
            token = request.get('token') if args.editor else plan_current(profile, targets)['token']
            initialize(profile, targets, token, args.editor)
            if not args.editor and targets:
                report = sync_all()
                print(json.dumps(report))
                if not report['succeeded']:
                    raise SystemExit(1)
            else:
                print(json.dumps(display))
    except (OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        cli.error(str(error))


if __name__ == '__main__':
    main()
