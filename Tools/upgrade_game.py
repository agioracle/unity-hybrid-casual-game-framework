#!/usr/bin/env python3
"""Preview adding simulated purchases to a generated ad game, or create an upgraded copy."""
import argparse
import json
from pathlib import Path
import shutil
import tempfile

from create_game import ROOT, generate, plan


def upgrade(source, destination=None, cloud=False):
    source = Path(source).resolve(strict=True)
    if (source / 'Temp/UnityLockfile').exists():
        raise ValueError('Close the source editor before copying.')
    profile = json.loads((source / 'game-profile.json').read_text())
    options = profile['modules']
    if 'ads' not in options or 'account' in options:
        raise ValueError('Choose a generated offline ad game without account or purchases.')
    original = plan(profile['game'], profile['gameId'], options, profile['platform'])
    if original != profile:
        raise ValueError('Unrecognized project profile.')
    updated = plan(profile['game'], profile['gameId'], options + ['iap'] + (['cloud'] if cloud else []), profile['platform'])
    roots = ['Assets', 'Packages', 'ProjectSettings', 'Sources', 'README.md', 'README.zh-CN.md', 'LICENSE', '.gitignore']
    for name in roots:
        path = source / name
        if path.is_symlink() or (path.is_dir() and any(p.is_symlink() for p in path.rglob('*'))):
            raise ValueError('Refusing linked project content in ' + name)
    for suffix in ('App', 'MiniGame'):
        settings = (source / ('Assets/Settings/FrameworkSettings_' + suffix + '.asset')).read_text()
        if 'gameId: ' + profile['gameId'] not in [line.strip() for line in settings.splitlines()]:
            raise ValueError('Saved game ID does not match profile.')
    with tempfile.TemporaryDirectory() as tmp:
        before = generate(Path(tmp) / 'before', original)
        after = generate(Path(tmp) / 'after', updated)
        # Never replace a game, project settings, or a pre-existing Unity GUID.
        changes = []
        for path in sorted(after.rglob('*')):
            if not path.is_file():
                continue
            rel = path.relative_to(after)
            if rel.parts[:2] == ('Assets', 'Settings') or rel.parts[0] == 'ProjectSettings':
                continue
            old = before / rel
            user = source / rel
            if old.exists():
                if path.suffix == '.meta' or path.read_bytes() == old.read_bytes():
                    continue
                if not user.is_file() or user.read_bytes() != old.read_bytes():
                    raise ValueError(f'Customized file needs a manual merge: {rel}')
            elif user.exists():
                raise ValueError(f'New file would collide with {rel}')
            changes.append(str(rel))
        if destination is not None:
            target = Path(destination).resolve()
            if Path(destination).is_symlink() or source in target.parents or target.exists() or not target.parent.is_dir():
                raise ValueError('Select a new directory outside the original game.')
            if ROOT in target.parents and ROOT / 'IsolatedProjects' not in target.parents:
                raise ValueError('Select a directory outside the framework.')
            if any((p / 'ProjectSettings/ProjectVersion.txt').exists() for p in target.parents if p != ROOT):
                raise ValueError('Do not nest Unity projects.')
            target.mkdir()
            for name in roots:
                path = source / name
                if path.is_dir():
                    shutil.copytree(path, target / name)
                elif path.is_file():
                    shutil.copy2(path, target / name)
            for rel in changes:
                output = target / rel
                output.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(after / rel, output)
        return {'profile': updated, 'changes': changes, 'preview': destination is None}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('--output', type=Path, help='New game folder. Omit to preview.')
    parser.add_argument('--cloud', action='store_true')
    args = parser.parse_args()
    try:
        print(json.dumps(upgrade(args.source, args.output, args.cloud), indent=2))
    except (KeyError, ValueError, OSError) as error:
        parser.error(str(error))
