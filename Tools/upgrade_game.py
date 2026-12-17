#!/usr/bin/env python3
"""Preview adding simulated purchases to a generated ad game, or create an upgraded copy."""
import argparse
import json
from pathlib import Path
import shutil
import sys
import tempfile

sys.dont_write_bytecode = True
from creation.generator import generate, project_plan, publish
from creation.game_plan import destination as new_folder, require_current_profile


def upgrade(source, destination=None, cloud=False):
    source = Path(source).resolve(strict=True)
    if (source / '.hcgf-profile.json').exists() or (source / '.hcgf/initializing').exists():
        raise ValueError('Upgrade a fully initialized main game, never a platform copy.')
    if (source / 'Temp/UnityLockfile').exists():
        raise ValueError('Close the source editor before copying.')
    profile = json.loads((source / 'game-profile.json').read_text())
    require_current_profile(profile)
    options = profile['requestedModules']
    installed = profile['resolvedModules']

    def rebuild(selection):
        return project_plan(profile['gameId'], selection, profile['platform'],
                            profile['configSource'], profile['displayName'], profile['generatorVersion'])

    if 'ads' not in installed or 'account' in installed:
        raise ValueError('Choose a generated offline ad game without account or purchases.')
    original = rebuild(options)
    if original != profile:
        raise ValueError('Unrecognized project profile.')
    # This specific migration demonstrates a permanent remove-ads product.
    updated = rebuild(options + ['iap', 'entitlements'] + (['cloud'] if cloud else []))
    roots = ['Assets', 'Packages', 'ProjectSettings', 'Sources', 'README.md', 'README.zh-CN.md', 'LICENSE', '.gitignore']
    if profile['platform'] == 'Shared':
        roots.extend(['Tools', 'game-platforms.json'])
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
            if profile['platform'] == 'Shared' and rel.name in ('README.md', 'README.zh-CN.md') and len(rel.parts) == 1:
                continue  # In-place initialization retains the project's own documentation.
            if rel.parts[:2] == ('Assets', 'Settings') or rel.parts[0] in ('ProjectSettings', 'Sources'):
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
            target = new_folder(destination)
            if source in target.parents:
                raise ValueError('Choose a directory outside the original game.')
            with tempfile.TemporaryDirectory(prefix='.upgrade-', dir=target.parent) as stage:
                output = Path(stage) / 'project'
                output.mkdir()
                for name in roots:
                    path = source / name
                    if path.is_dir():
                        shutil.copytree(path, output / name)
                    elif path.is_file():
                        shutil.copy2(path, output / name)
                for rel in changes:
                    (output / rel).parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(after / rel, output / rel)
                publish(output, target)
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
