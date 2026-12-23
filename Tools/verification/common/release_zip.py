"""Exercise trusted GitHub source ZIPs without copying game files from the checkout."""
import json
import stat
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET

from verification.common.reports import test_result


def archive_test_result(xml, code, mode):
    result = test_result(xml, code)
    if result['status'] == 'Passed':
        required = {
            'EditMode': {'HCGF.Tests.FrameworkEditModeTests.Documentation_BilingualPairs_SkillFrontmatter_AndRelativeLinks_AreValid'},
            'PlayMode': {'Game.Tests.PlayMode.StarterPlayTests.BootInteractAndReload',
                         'HCGF.Tests.YooSceneLifecycleTests.ActualScene_CanceledLoadUnloads_ThenCanReloadAndShutdown'},
        }[mode]
        passed = {t.get('fullname') for t in ET.parse(xml).iter('test-case') if t.get('result') == 'Passed'}
        if required - passed:
            result.update(status='Failed', reason='Missing regression tests: ' + ', '.join(sorted(required - passed)))
    return result


def extract_project(archive, destination):
    # Require a single GitHub-style enclosing directory. Never merge into an existing project.
    destination.mkdir()
    with zipfile.ZipFile(archive) as source:
        roots = set()
        seen = set()
        for entry in source.infolist():
            name = entry.filename.rstrip('/')
            parts = name.split('/')
            if (any(p in ('', '.', '..') for p in parts) or '\\' in name or ':' in name or
                    stat.S_ISLNK(entry.external_attr >> 16) or name.casefold() in seen):
                raise ValueError('Unsafe or duplicate ZIP entry: ' + name)
            roots.add(parts[0])
            seen.add(name.casefold())
        if len(roots) != 1:
            raise ValueError('Expected one source ZIP root')
        source.extractall(destination)
    project = destination / roots.pop()
    for name in ('AGENTS.md', 'Docs/PROJECT_STRUCTURE.md', '.agents/skills', 'Tools/create_game.py',
                 'Assets/Editor/Creation/CreateGameWindow.cs', 'Assets/Game/Scenes/Boot.unity',
                 'Packages/manifest.json', 'ProjectSettings/ProjectVersion.txt'):
        if not (project / name).exists():
            raise ValueError('Incomplete source ZIP: ' + name)
    for name in ('Library', 'Temp', 'game-profile.json', '.hcgf-profile.json', 'game-platforms.json',
                 'Assets/Game/Bootstrap', 'Assets/Editor/InitializeProbe.cs', 'Assets/Editor/InitializeProbe.cs.meta'):
        if (project / name).exists():
            raise ValueError('Expected a clean source ZIP: ' + name)
    return project


def check_initialized(project, config, modules):
    # Without both markers the documentation test would silently take its package-only branch.
    if not (project / 'AGENTS.md').is_file() or not (project / 'Docs').is_dir():
        raise ValueError('Initialization removed the repository documentation context')
    profile = json.loads((project / 'game-profile.json').read_text())
    targets = json.loads((project / 'game-platforms.json').read_text())['targets']
    if (profile['platform'] != 'Shared' or targets or profile['configSource'] != config or
            profile['requestedModules'] != sorted(modules) or not set(modules) <= set(profile['resolvedModules'])):
        raise ValueError('Wizard selection mismatch')
    if not any((project / '.hcgf').glob('init-*/files/committed.json')) or (project / 'Assets/Editor/Creation').exists():
        raise ValueError('In-place initialization did not finish')
    kits = profile['kits']
    folder = project / 'Assets/Template/Modules'
    if (not modules and kits) or folder.exists() != bool(kits) or any(not (folder / kit).is_dir() for kit in kits):
        raise ValueError('Unexpected kit layout: ' + str(kits))
    for asmdef in folder.rglob('*.asmdef'):
        if not any(asmdef.is_relative_to(folder / kit) for kit in kits):
            raise ValueError('Unselected kit retained: ' + str(asmdef))
    if not (project / 'Assets/Game/Core/Game.Core.asmdef').is_file():
        raise ValueError('Missing shared game assembly')
    for path in ('Assets/Game/Data', 'Assets/Game/Core/Configs', 'Assets/Editor/Config'):
        if (project / path).exists() != (config != 'none'):
            raise ValueError('Wrong config layout: ' + path)
    if config != 'none':
        subprocess.run([sys.executable, '-B', 'Sources/ConfigSource/export_configs.py', '--check'],
                       cwd=project, check=True, timeout=120)
    return dict(config=config, modules=profile['resolvedModules'], kits=kits)
