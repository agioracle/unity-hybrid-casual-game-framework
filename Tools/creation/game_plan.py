"""Resolve authoring choices separately from assembly references. No runtime scanning."""
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import shutil
import sys

ROOT = Path(__file__).resolve().parents[2]
CATALOG = ROOT / 'Tools/creation/game_modules.json'
TARGETS = {'Android': 'SwitchToAndroidApp', 'iOS': 'SwitchToIosApp',
           'WeChat': 'SwitchToWeChatMiniGame', 'Douyin': 'SwitchToDouyinMiniGame'}
PLATFORM_NOTES = {
    'iOS': 'The generated iOS project targets iOS 15.0 or later for Xcode compatibility.',
    'Douyin': 'Includes com.unity.nuget.newtonsoft-json 3.2.1 for the Douyin SDK editor tools. Install the SDK separately.',
}


def closure(graph, roots):
    ordered, visiting, reasons = [], set(), {}

    def visit(key):
        if key in visiting:
            raise ValueError('Dependency cycle at ' + key)
        if key not in graph:
            raise ValueError('Unknown dependency: ' + key)
        if key in ordered:
            return
        visiting.add(key)
        for child in sorted(set(graph[key])):
            reasons.setdefault(child, []).append(key)
            visit(child)
        visiting.remove(key)
        ordered.append(key)

    for root in sorted(set(roots)):
        visit(root)
    return ordered, reasons


def resolve_modules(rows, requested, config):
    modules = {m['id']: m for m in rows}
    if len(modules) != len(rows):
        raise ValueError('Duplicate module ID')
    fixed = [k for k, m in modules.items() if m['group'] in ('Required', 'Included')]
    for key in requested:
        if key not in modules or modules[key]['group'] in ('Required', 'Included', 'Internal'):
            raise ValueError('Unknown or non-selectable module: ' + key)
    if 'tables' in modules:
        data = set(LOCAL_DATA).intersection(requested)
        if config == 'none' and data:
            raise ValueError('Select JSON or Excel to use tables or localization.')
        if config != 'none' and not data:
            fixed.extend(LOCAL_DATA)
    graph = {k: m.get('requires', []) for k, m in modules.items()}
    selected, reasons = closure(graph, fixed + list(requested) + (['config'] if config != 'none' else []))
    if config == 'none' and 'config' in selected:
        raise ValueError('A selected module requires configuration tables')
    seen = set()
    for key in selected:
        item = modules[key]
        if set(item.get('conflicts', [])) & set(selected):
            raise ValueError('Conflicting module: ' + key)
        installer = item.get('installer')
        if installer:
            if installer in seen or not re.fullmatch(r'[A-Za-z_][\w.]*', installer):
                raise ValueError('Invalid or duplicate installer: ' + installer)
            seen.add(installer)
    return [modules[k] for k in selected], reasons


def module_source():
    # Create Game keeps the original kit inputs outside Unity after trimming Assets.
    return ROOT / 'Tools/creation/offline' if (ROOT / 'game-profile.json').exists() else ROOT


def assembly_graph():
    specs, paths, guids = {}, {}, {}
    for folder in (ROOT / 'Packages/com.hcgf.framework/Runtime', module_source() / 'Assets/Template/Modules'):
        for path in sorted(folder.rglob('*.asmdef')):
            spec = json.loads(path.read_text())
            key = spec['name']
            guid = re.search(r'^guid: (\w+)', Path(str(path) + '.meta').read_text(), re.M)[1]
            if key in specs or guid in guids:
                raise ValueError('Duplicate assembly name or GUID: ' + key)
            specs[key], paths[key], guids[guid] = spec, path, key
    external = {'UniTask', 'R3.Unity', 'VContainer', 'UnityEngine.UI', 'YooAsset'}
    sdk = {'HCGF.Platform.WeChat': {'Wx'},
           'HCGF.Platform.Douyin': {'TTLitJson', 'TTWebGL', 'com.bytedance.ttsdk.ref'}}
    graph = {}
    for key, spec in specs.items():
        graph[key] = []
        for ref in spec.get('references', []):
            if ref.startswith('GUID:'):
                if ref[5:] not in guids:
                    raise ValueError('Unresolved assembly GUID: ' + ref)
                ref = guids[ref[5:]]
            if ref not in external and ref not in sdk.get(key, set()):
                graph[key].append(ref)
    return graph, paths


def resolve_assemblies(rows):
    direct = sorted({a for row in rows for a in row['assemblies']})
    graph, paths = assembly_graph()
    assemblies, _ = closure(graph, direct)
    base = module_source() / 'Assets/Template/Modules'
    folders = sorted({paths[k].parent.relative_to(base) for k in assemblies if paths[k].is_relative_to(base)})
    kits = [f.as_posix() for f in folders if not any(p in folders for p in f.parents)]
    return direct, assemblies, kits


SCHEMA_VERSION = 2
GENERATOR_VERSION = '2.3'
LOCAL_DATA = ('tables', 'localization')


def selected_kit_file(profile, path):
    for folder, module in [('CheckIn', 'checkin'), ('Quests', 'quests')]:
        prefix = 'Assets/Template/Modules/LiveOps/' + folder
        if path == prefix + '.meta' or path.startswith(prefix + '/'):
            return module in profile['resolvedModules']
    return True


def require_current_profile(profile):
    if (not isinstance(profile, dict) or profile.get('schemaVersion') != SCHEMA_VERSION
            or profile.get('generatorVersion') != GENERATOR_VERSION):
        raise ValueError('Expected a current Create Game profile.')


def module_catalog(version):
    if version != GENERATOR_VERSION:
        raise ValueError('Unsupported generator version')
    return json.loads(CATALOG.read_text())['modules']


def dependency_labels(profile, installed=()):
    """Describe new, implicit capabilities without changing the persisted profile contract."""
    rows = module_catalog(profile['generatorVersion'])
    titles = {row['id']: row['title'] for row in rows}
    requested = profile['requestedModules']
    items, reasons = resolve_modules(rows, requested, profile['configSource'])
    excluded = set(installed) | set(requested)
    if profile['configSource'] != 'none':
        excluded.add('config')
    labels = []
    for item in items:
        key = item['id']
        if key in excluded or item['group'] in ('Required', 'Included', 'Local data'):
            continue
        parents = ', '.join(titles[parent] for parent in sorted(set(reasons[key])))
        labels.append(item['title'] + '\n    Required by ' + parents)
    return labels


def game_name(name):
    name = name.strip() if isinstance(name, str) else ""
    if not name or len(name) > 80 or re.search(r'[\x00-\x1f/\\:*?"<>|]', name):
        raise ValueError('Enter a valid Game Name (1–80 characters)')
    return name


def project_plan(game_id, requested=(), platform='Android', config='json', name=None, version=GENERATOR_VERSION):
    if not re.fullmatch(r'[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+', game_id) or len(game_id) > 96:
        raise ValueError('Use a permanent lowercase ID such as com.studio.game')
    if (platform != 'Shared' and platform not in TARGETS) or config not in ('none', 'json', 'excel'):
        raise ValueError('Unknown platform or configuration source')
    name = game_name(game_id if name is None else name)
    rows = module_catalog(version)
    requested = sorted(set(requested))
    items, reasons = resolve_modules(rows, requested, config)
    direct, assemblies, kits = resolve_assemblies(items)
    resolved = [m['id'] for m in items]
    automatic = [m['title'] + ' ← ' + ', '.join(reasons[m['id']])
                 for m in items if m['id'] not in requested and m['group'] not in ('Required', 'Included', 'Local data')
                 and m['id'] != 'config']
    return dict(schemaVersion=SCHEMA_VERSION, generatorVersion=version, unity='2022.3.62f3', gameId=game_id,
                displayName=name, platform=platform, platformNote=PLATFORM_NOTES.get(platform, ''),
                configSource=config, requestedModules=requested,
                resolvedModules=resolved, dependencies=automatic, kits=kits, directAssemblies=direct,
                assemblies=assemblies, simulations=[m['simulation'] for m in items if 'simulation' in m])


def destination(path):
    path = Path(path)
    if path.is_symlink() or path.exists() or not path.parent.is_dir():
        raise ValueError('Choose a new directory in an existing parent folder')
    target = path.resolve()
    if not os.access(target.parent, os.W_OK):
        raise ValueError('Destination is not writable')
    for folder in target.parents:
        if folder == ROOT and ROOT / 'IsolatedProjects' in target.parents:
            continue
        if (folder / 'ProjectSettings/ProjectVersion.txt').is_file():
            raise ValueError('Do not nest Unity projects')
    return target


def preflight(profile):
    if sys.version_info < (3, 9):
        raise ValueError('Python 3.9+ required')
    if profile['configSource'] == 'excel':
        if not importlib.util.find_spec('openpyxl'):
            raise ValueError('Excel requires openpyxl==3.1.5 in the selected Python')
        executable = os.environ.get('HCGF_DOTNET', 'dotnet')
        if not shutil.which(executable):
            raise ValueError('Excel requires .NET 10. Set HCGF_DOTNET to its executable.')
        result = subprocess.run([executable, '--list-runtimes'],
                                capture_output=True, text=True, timeout=15)
        if result.returncode or 'Microsoft.NETCore.App 10.' not in result.stdout:
            raise ValueError('Excel requires .NET 10. Set HCGF_DOTNET to its executable.')
        if not (ROOT / 'Sources/ConfigSource/Luban/Tools/Luban.dll').is_file():
            raise ValueError('Missing Luban compiler')
