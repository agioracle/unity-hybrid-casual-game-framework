#!/usr/bin/env python3
"""Preview adding simulated purchases to a generated ad game, or create an upgraded copy."""
import argparse
import json
import os
import re
from urllib.parse import unquote
from pathlib import Path
import shutil
import sys
import tempfile

sys.dont_write_bytecode = True
from creation.generator import generate, project_plan, publish
from creation.game_plan import GENERATOR_VERSION, SCHEMA_VERSION, TARGETS, destination as new_folder, require_current_profile
from common.project_files import checked, sha

DOCS = ('README.md', 'README.zh-CN.md', 'AGENTS.md', 'Docs', '.agents/skills')


def preflight(source):
    if checked(source, '.hcgf-profile.json').exists():
        raise ValueError('Upgrade a fully initialized main game, never a platform copy.')
    if checked(source, 'Temp/UnityLockfile').exists():
        raise ValueError('Close the source editor before copying.')
    for name in ['.hcgf/initializing', '.hcgf/adding-modules',
                 *(f'{root}/.{target}-sync' for root in ('TargetPlatforms', 'IsolatedProjects/Profiles') for target in TARGETS)]:
        if checked(source, name).exists():
            raise ValueError('Operation pending, recover before upgrading: ' + name)
    return json.loads(checked(source, 'game-profile.json').read_text())


def files_under(root, names):
    for name in names:
        path = checked(root, name)
        if path.is_file():
            yield Path(name)
        elif path.is_dir():
            for child in path.rglob('*'):
                if child.is_symlink():
                    raise ValueError('Refusing linked project content: ' + str(child.relative_to(root)))
                if child.is_file():
                    yield child.relative_to(root)


def readme_links(text):
    # Inline destinations (including balanced parentheses), reference definitions and HTML links.
    text = re.sub(r'(?ms)^ {0,3}(\x60{3,}|~{3,})[^\n]*\n.*?^ {0,3}\1\s*$|\x60[^\x60\n]*\x60', '', text)
    for match in re.finditer(r'(?:\]\(\s*|^ {0,3}\[[^]\n]+\]:\s*)(?:<([^>\n]+)>|((?:\\.|[^()\s]|\([^()\n]*\))+))'
                             r'|<(?:a|img)\b[^>]*?\b(?:href|src)=["\x27]([^"\x27]+)', text, re.I | re.M):
        raw = next(g for g in match.groups() if g)
        if not raw.startswith(('#', '/', '?')) and not re.match(r'^[a-zA-Z][\w+.-]*:', raw):
            yield unquote(re.split('[?#]', raw)[0]).replace('\\(', '(').replace('\\)', ')')


def broken_links(root, files, planned=None):
    broken = set()
    for rel in files:
        if rel.suffix.lower() != '.md':
            continue
        if not (rel.name.lower().startswith('readme') or rel.parts[0] in ('Docs', 'AGENTS.md', '.agents')):
            continue
        for link in readme_links((root / rel).read_text(encoding='utf-8')):
            target = Path(os.path.normpath(rel.parent / link))
            if not target.parts:
                continue
            if '..' in target.parts or target.is_absolute():
                raise ValueError('Document link outside project: ' + str(rel) + ' -> ' + str(target))
            exists = target in planned if planned is not None else checked(root, target).exists()
            if not exists:
                broken.add(f'{rel.as_posix()} -> {target.as_posix()}')
    return broken


def verify_guids(source, files, after, incoming):
    seen = {}
    for path in sorted(files | incoming):
        if path.parts[0] not in ('Assets', 'Packages') or path.suffix != '.meta':
            continue
        with ((after if path in incoming else source) / path).open('rb') as stream:
            match = re.search(rb'^guid: ([0-9a-fA-F]{32})[ \t]*\r?$', stream.read(256), re.M)
        if not match or match[1] == b'0' * 32:
            raise ValueError('Invalid Unity metadata: ' + str(path))
        guid = match[1].lower()
        if guid in seen:
            raise ValueError(f'GUID collision: {path} and {seen[guid]}')
        seen[guid] = path


def check_links(missing, previous):
    if missing - previous:
        raise ValueError('New broken document links: ' + ', '.join(sorted(missing - previous)))


def compatibility(source, cloud=False):
    """No historical generator is inferred from the current checkout."""
    source = Path(source).resolve(strict=True)
    profile = preflight(source)
    report = dict(sourceGenerator=profile.get('generatorVersion'), targetGenerator=GENERATOR_VERSION,
                  readOnly=True, excluded=exclusions(source, profile.get('platform') == 'Shared'))
    if profile.get('generatorVersion') != GENERATOR_VERSION or profile.get('schemaVersion') != SCHEMA_VERSION:
        return dict(report, supported=False, reason='missing_historical_baseline',
                    threeWay={'original': 'unavailable', 'customized': 'unknown', 'candidate': 'not compared'})
    return dict(report, supported=True, **upgrade(source, cloud=cloud))


def exclusions(source, shared):
    copied = {*roots_for(shared), 'game-profile.json', '.agents'}
    return sorted({'.hcgf', 'TargetPlatforms', 'IsolatedProjects', '.agents except skills'} |
                  {p.name for p in source.iterdir() if p.name not in copied})


def roots_for(shared):
    base = ['Assets', 'Packages', 'ProjectSettings', 'Sources', *DOCS, 'LICENSE', '.gitignore']
    return base + (['Tools', 'game-platforms.json'] if shared else [])


def upgrade(source, destination=None, cloud=False):
    source = Path(source).resolve(strict=True)
    profile = preflight(source)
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
    roots = roots_for(profile['platform'] == 'Shared')
    files = set(files_under(source, roots))
    for required in ('Assets/Game/Scenes/Boot.unity', 'Packages/manifest.json', 'ProjectSettings/EditorBuildSettings.asset'):
        if Path(required) not in files:
            raise ValueError('Missing required project file: ' + required)
    if destination is not None:
        saved = {p: sha(source / p) for p in files | {Path('game-profile.json')}}
    existing = broken_links(source, files)
    for suffix in ('App', 'MiniGame'):
        preset = Path(f'Assets/Settings/FrameworkSettings_{suffix}.asset')
        if preset.with_suffix('.asset.meta') not in files:
            raise ValueError('Missing Unity metadata: ' + str(preset))
        settings = (source / preset).read_text()
        if re.findall(r'^ *gameId: *(.*?) *$', settings, re.M) != [profile['gameId']]:
            raise ValueError('Saved game ID does not match profile.')
        salts = re.findall(r'^ +integritySalt: *(.*?) *$', settings, re.M)
        if len(salts) != 1 or salts[0].strip("\"' ") in ('', 'hcgf-change-me-per-game'):
            raise ValueError('Missing game integrity salt: ' + suffix)
    with tempfile.TemporaryDirectory() as tmp:
        before = generate(Path(tmp) / 'before', original)
        after = generate(Path(tmp) / 'after', updated)
        guard = Path('Assets/Editor/Validation/DevelopmentAdapterGuard.cs')
        if (before / guard).is_file() and (guard not in files or
                (source / guard).read_text() != (before / guard).read_text()):
            raise ValueError('Restore the development build guard before adding simulated services: ' + str(guard))
        # Never replace a game, project settings, or a pre-existing Unity GUID.
        changes, customized = [], []
        for path in sorted(after.rglob('*')):
            if not path.is_file():
                continue
            rel = path.relative_to(after)
            if rel.as_posix() in DOCS:
                continue  # In-place initialization retains the project's own documentation.
            if rel.parts[:2] == ('Assets', 'Settings') or rel.parts[0] in ('ProjectSettings', 'Sources'):
                continue
            old = before / rel
            user = source / rel
            if old.exists():
                if path.suffix == '.meta':
                    if rel.parts[0] == 'Assets' and user.with_suffix('').exists() and not user.is_file():
                        raise ValueError('Missing Unity metadata: ' + str(rel))
                    continue
                if path.read_bytes() == old.read_bytes():
                    if not user.is_file() or user.read_bytes() != old.read_bytes():
                        customized.append(str(rel))
                    continue
                if not user.is_file() or user.read_bytes() != old.read_bytes():
                    raise ValueError(f'Customized file needs a manual merge: {rel}')
            elif user.exists():
                raise ValueError(f'New file would collide with {rel}')
            changes.append(str(rel))
        incoming = {Path(name) for name in changes}
        verify_guids(source, files, after, incoming)
        planned = files | incoming
        planned.update(parent for rel in list(planned) for parent in rel.parents)
        for name in roots:
            folder = source / name
            if folder.is_dir():
                planned.add(Path(name))
                planned.update(child.relative_to(source) for child in folder.rglob('*') if child.is_dir())
        check_links(broken_links(source, files - incoming, planned) | broken_links(after, incoming, planned), existing)
        if destination is not None:
            target = new_folder(destination)
            if source in target.parents:
                raise ValueError('Choose a directory outside the original game.')
            with tempfile.TemporaryDirectory(prefix='.upgrade-', dir=target.parent) as stage:
                output = Path(stage) / 'project'
                output.mkdir()
                for name in roots:
                    path = checked(source, name)
                    if path.is_dir():
                        shutil.copytree(path, output / name, symlinks=True)
                    elif path.is_file():
                        shutil.copy2(path, output / name)
                list(files_under(output, roots))  # reject links introduced during staging
                for rel in changes:
                    (output / rel).parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(after / rel, output / rel)
                check_links(broken_links(output, files_under(output, roots)), existing)
                actual = {p: sha(source / p) for p in files_under(source, [*roots, 'game-profile.json'])}
                if preflight(source) != profile or saved != actual:
                    raise ValueError('Source changed during upgrade.')
                expected = {**saved, **{p: sha(after / p) for p in incoming}}
                if expected != {p: sha(output / p) for p in files_under(output, [*roots, 'game-profile.json'])}:
                    raise ValueError('Upgraded files differ from preview.')
                publish(output, target)
        return {'profile': updated, 'changes': changes, 'preview': destination is None,
                'threeWay': {'baseline': GENERATOR_VERSION, 'customizedOrMissing': customized,
                             'candidateChanges': changes},
                'existingBrokenLinks': sorted(existing), 'excluded': exclusions(source, profile.get('platform') == 'Shared')}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('--output', type=Path, help='New game folder. Omit to preview.')
    parser.add_argument('--cloud', action='store_true')
    parser.add_argument('--compatibility', action='store_true', help='Read-only version check and upgrade preview')
    args = parser.parse_args()
    if args.compatibility and args.output:
        parser.error('--compatibility is read-only and cannot write --output')
    try:
        print(json.dumps(compatibility(args.source, args.cloud) if args.compatibility else upgrade(args.source, args.output, args.cloud), indent=2))
    except (KeyError, ValueError, OSError) as error:
        parser.error(str(error))
