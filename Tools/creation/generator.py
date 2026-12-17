#!/usr/bin/env python3
"""Stage game files for initialization, upgrade comparisons and regression tests."""
import ctypes
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import sys
import tempfile
import uuid

from creation.game_plan import (ROOT, CATALOG, TARGETS, module_catalog, selected_kit_file,
                                destination as new_folder, require_current_profile, preflight, project_plan)

GAME = Path('Assets/Game')
EDITOR = Path('Assets/Editor')
SOURCE = Path('Sources/ConfigSource')
TEMPLATES = ROOT / 'Tools/creation/templates'


def input_path(rel, profile):
    """Map a staged Unity path to the exact input hashed by preview and copied by write_game."""
    if not rel.is_relative_to(GAME) or rel in (GAME / 'Scenes.meta', GAME / 'Scenes/Boot.unity.meta'):
        return ROOT / rel
    path = TEMPLATES / rel.relative_to('Assets')
    if rel in (GAME / 'Bootstrap/SelectionInstaller.cs', GAME / 'Tests/PlayMode/StarterPlayTests.cs'):
        return path.with_suffix('.cs.in')
    if rel == GAME / 'Bootstrap/StartupMessage.cs' and profile['configSource'] == 'none':
        return path.with_suffix('.plain.cs.in')
    return path


def inputs(p):
    yield from map(Path, ['ProjectSettings', 'Packages/manifest.json', 'Packages/packages-lock.json',
                          'Packages/com.hcgf.framework', 'Assets/Packages', 'Assets/packages.config',
                          'Assets/NuGet.config', 'Assets/link.xml', 'LICENSE', '.gitignore',
                          'Assets/Settings/FrameworkSettings_App.asset', 'Assets/Settings/FrameworkSettings_MiniGame.asset'])
    yield EDITOR / 'HCGF.Project.Editor.asmdef'
    yield EDITOR / 'Platforms.meta'
    yield EDITOR / 'Platforms/SettingsProfile.cs'
    if p['platform'] == 'Shared':
        yield EDITOR / 'Platforms/PlatformSyncWindow.cs'
        yield EDITOR / 'ManageModulesWindow.cs'
    for item in ['Scenes/Boot.unity', 'Art/Fonts', 'Features/Startup', 'Features/Game.Features.asmdef',
                 'Bootstrap/GameLifetimeScope.cs', 'Bootstrap/GameEntry.cs', 'Bootstrap/LocalAssets.cs',
                 'Bootstrap/Game.Bootstrap.asmdef', 'Bootstrap/SelectionInstaller.cs', 'Bootstrap/StartupMessage.cs',
                 'Tests/PlayMode/Game.Tests.PlayMode.asmdef',
                 'Tests/PlayMode/StarterPlayTests.cs', 'Tests/PlayMode/IsolatedGameTest.cs']:
        yield GAME / item
    yield GAME / 'Core/AssemblyInfo.cs'
    if p['configSource'] == 'none':
        yield GAME / 'Core/Game.Core.asmdef'
    for kit in p['kits']:
        yield Path('Assets/Template/Modules') / kit
    if p['configSource'] != 'none':
        yield EDITOR / 'Config/ConfigManifestRefreshTool.cs'
        for item in ['Core/Game.Core.asmdef', 'Bootstrap/GameConfigBootStep.cs',
                     'Data', 'Core/Configs']:
            yield GAME / item
        for item in ['JSON', 'export_configs.py', 'registration.enabled']:
            yield SOURCE / item
        if p['configSource'] == 'excel':
            for item in ['prepare_excel.py', 'Luban/Tools', 'Luban/luban_input.py', 'Luban/luban.conf']:
                yield SOURCE / item


def files(profile):
    for rel in inputs(profile):
        path = input_path(rel, profile)
        if not path.exists() or path.resolve() != path:
            raise ValueError('Missing or linked input: ' + str(rel))
        candidates = path.rglob('*') if path.is_dir() else [path]
        for child in candidates:
            if child.is_symlink():
                raise ValueError('Linked input: ' + str(child))
            if child.is_file() and child.name not in ('.gitkeep', '.DS_Store') and '__pycache__' not in child.parts:
                target = rel / child.relative_to(path)
                if selected_kit_file(profile, target.as_posix()):
                    yield target
        if not rel.is_relative_to('Assets'):
            continue
        for entry in [rel, *rel.parents]:
            if entry == Path('Assets'):
                break
            meta = Path(str(entry) + '.meta')
            metadata = input_path(meta, profile)
            if metadata.is_file():
                if metadata.resolve() != metadata:
                    raise ValueError('Linked metadata: ' + str(meta))
                yield meta


def preview(profile, target, *, current=False):
    target = ROOT if current else new_folder(target)
    preflight(profile)
    paths = sorted(set(files(profile)))
    digest = hashlib.sha256(json.dumps([profile, str(target)], sort_keys=True).encode())
    templates = [TEMPLATES / (name + '.cs.in') for name in template_names(profile)]
    if profile['simulations']:
        templates.append(TEMPLATES / 'DevelopmentAdapterGuard.cs.in')
    for f in [CATALOG, Path(__file__).resolve(), ROOT / 'Tools/creation/game_plan.py', *templates, *(input_path(r, profile) for r in paths)]:
        if f.is_symlink():
            raise ValueError('Refusing linked template: ' + str(f))
        digest.update(str(f.relative_to(ROOT)).encode())
        digest.update(hashlib.sha256(f.read_bytes()).digest())
    folders = {str(r.parent) for r in paths if (r.is_relative_to(GAME) or r.is_relative_to(EDITOR)) and r.suffix != '.meta'}
    if profile['configSource'] != 'none':
        folders.update(['Assets/Game/Data/Configs', 'Assets/Game/Core/Configs/Generated', str(SOURCE)])
    folders.add(str(EDITOR / 'Platforms'))
    if profile['simulations']:
        folders.add(str(EDITOR / 'Validation'))
    folders.update('Assets/Template/Modules/' + k for k in profile['kits'])
    folders.update(['Assets/Settings', 'Assets/Packages', 'Packages/com.hcgf.framework', 'ProjectSettings'])
    if profile['configSource'] == 'excel':
        folders.add('Sources/ConfigSource/Luban/Excels')
    if profile['configSource'] == 'json':
        folders.add('Sources/ConfigSource/JSON')
    return dict(profile, token=digest.hexdigest(), folders=sorted(folders), output=str(target))


def publish(stage, target):
    # rename() alone can replace an empty directory created during generation on POSIX.
    if os.name == 'nt':
        stage.rename(target)
        return
    libc = ctypes.CDLL(None, use_errno=True)
    a, b = os.fsencode(stage), os.fsencode(target)
    if sys.platform == 'darwin':
        result = libc.renamex_np(a, b, 4)  # RENAME_EXCL
    elif hasattr(libc, 'renameat2'):
        result = libc.renameat2(-100, a, -100, b, 1)  # AT_FDCWD, RENAME_NOREPLACE
    else:
        raise ValueError('Exclusive directory rename unavailable')
    if result:
        raise OSError(ctypes.get_errno(), os.strerror(ctypes.get_errno()), target)


def template_names(p):
    if p['platform'] != 'Shared':
        yield 'ApplyTarget'
    for key, name in [('account', 'DevelopmentAccountInstaller'), ('iap', 'DevelopmentStoreInstaller')]:
        if key in p['resolvedModules']:
            yield name


def install(p, template):
    enabled = p['resolvedModules']
    rows = {m['id']: m for m in module_catalog(p['generatorVersion'])}
    statements = []
    if 'config' in enabled:
        statements.append('GameConfigBootStep.Register(builder, configManifest);')
    for key in enabled:
        installer = rows[key].get('installer')
        if not installer:
            continue
        args = 'Settings.network' if key == 'network' else ''
        statement = f'new {installer}({args}).Install(builder);'
        if key in ('account', 'iap'):
            statement = '#if UNITY_EDITOR || DEVELOPMENT_BUILD\n            ' + statement + '\n            #endif'
        statements.append(statement)
    config = 'config' in enabled
    return render(template,
                  ADS=str('ads' in enabled).lower(),
                  CONFIG_FIELD='        [SerializeField] private Game.Core.Configs.ConfigManifest configManifest;\n' if config else '',
                  RESOLVER='configManifest.ResolveByLocation(location)' if config else 'null',
                  INSTALLERS=''.join('            ' + x + '\n' for x in statements))


def render(path, **values):
    code = path.read_text()
    for key, value in values.items():
        marker = '@' + key + '@'
        if code.count(marker) != 1:
            raise ValueError(f'Expected one {marker} in {path}')
        code = code.replace(marker, value)
    return code


def export(project, config):
    def run(script, *args):
        result = subprocess.run([sys.executable, '-B', str(project / SOURCE / script), *args],
                                cwd=project, capture_output=True, text=True, timeout=120)
        if result.returncode:
            raise ValueError((result.stderr or result.stdout)[-2500:])
    run('export_configs.py')
    if config == 'excel':
        run('prepare_excel.py', '--to', 'excel')
    run('export_configs.py', '--check')


def bind_platform_settings(project, target):
    """Bind just the stock Boot scope in a staged copy. Never edit the source preset."""
    settings = project / 'Assets/Settings'
    scene = project / GAME / 'Scenes/Boot.unity'
    override = settings / 'Platforms' / (target + '.asset')
    if target not in TARGETS:
        return
    if not override.exists() and override.with_suffix('.asset.meta').exists():
        raise ValueError('Missing platform override asset: ' + str(override))
    if target not in ('WeChat', 'Douyin') and not override.exists():
        return

    def guid(path):
        meta = Path(str(path) + '.meta')
        match = meta.is_file() and re.search(r'^guid: ([a-f0-9]{32})$', meta.read_text(), re.M)
        if not match:
            raise ValueError('Missing or invalid Unity metadata: ' + str(meta))
        return match[1]

    text = scene.read_text()
    if not override.exists() and '  settings: {fileID: 11400000,' not in text:
        return  # Camera-only host or custom Boot with no preset.
    # Unity keeps the script GUID when a game moves its scope. Resolve candidates by
    # their serialized identity and leave scenes with a custom scope untouched.
    scope_file = project / GAME / 'Bootstrap/GameLifetimeScope.cs'
    candidates = [scope_file] if scope_file.is_file() else (project / 'Assets').rglob('GameLifetimeScope.cs')
    scripts = {f'm_Script: {{fileID: 11500000, guid: {guid(path)},' for path in candidates}
    blocks = re.split(r'(?=^--- !u!)', text, flags=re.M)
    scopes = [i for i, block in enumerate(blocks) if any(script in block for script in scripts)]
    if len(scopes) != 1:
        if override.exists():
            raise ValueError('Cannot bind platform override without one GameLifetimeScope: ' + str(override))
        return
    index = scopes[0]
    block = blocks[index]
    app = guid(settings / 'FrameworkSettings_App.asset')
    mini = guid(settings / 'FrameworkSettings_MiniGame.asset')
    field = re.search(r'^  settings: \{fileID: 11400000, guid: ([a-f0-9]{32}), type: 2\}$', block, re.M)
    if not field or field[1] not in (app, mini):
        if override.exists():
            raise ValueError('Custom Boot settings require an explicit platform binding: ' + str(override))
        return
    line = field[0]
    if target in ('WeChat', 'Douyin'):
        line = line.replace(app, mini)
    if override.exists():
        script = project / 'Packages/com.hcgf.framework/Runtime/Bootstrap/Preset/PlatformSettingsOverride.cs'
        if f'm_Script: {{fileID: 11500000, guid: {guid(script)},' not in override.read_text():
            raise ValueError('Invalid PlatformSettingsOverride: ' + str(override))
        binding = '  platformOverride: {fileID: 11400000, guid: ' + guid(override) + ', type: 2}'
        if re.search(r'^  platformOverride:', block, re.M):
            if '  platformOverride: {fileID: 0}' not in block:
                raise ValueError('Existing Boot platform override conflicts with ' + str(override))
            block = block.replace('  platformOverride: {fileID: 0}', binding)
        else:
            line += '\n' + binding
    blocks[index] = block.replace(field[0], line, 1)
    if ''.join(blocks) != text:
        scene.write_text(''.join(blocks))


def prepare_platform(project, platform):
    bind_platform_settings(project, platform)
    if platform == 'iOS':
        # Xcode 27.1 rejects Unity 2022's default deployment target of 12.0.
        settings = project / 'ProjectSettings/ProjectSettings.asset'
        minimum = re.search(r'^  iOSTargetOSVersionString: (\d+)', settings.read_text(), re.M)
        if minimum and int(minimum[1]) < 15:
            settings.write_text(re.sub(r'^  iOSTargetOSVersionString: .*$', '  iOSTargetOSVersionString: 15.0',
                                       settings.read_text(), flags=re.M))
    if platform == 'Douyin':
        # The provisioned SDK's ttsdk_tools.dll needs Newtonsoft.Json 13 on first import.
        key, version = 'com.unity.nuget.newtonsoft-json', '3.2.1'
        for file, value in [('manifest.json', version), ('packages-lock.json', dict(
                version=version, depth=0, source='registry', dependencies={}, url='https://packages.unity.com'))]:
            path = project / 'Packages' / file
            document = json.loads(path.read_text())
            if document['dependencies'].setdefault(key, value) != value:
                raise ValueError('Review existing Douyin Newtonsoft dependency before generating.')
            path.write_text(json.dumps(document, indent=2) + '\n')


VALIDATION_META = 'fileFormatVersion: 2\nguid: 43a49f53d5a64cc685f4203b1eb583de\nfolderAsset: yes\n'


def module_scripts(profile):
    """Render just the managed scripts. Adding modules never runs the config exporter."""
    modules = profile['resolvedModules']
    platform = profile['platform']
    installer = GAME / 'Bootstrap/SelectionInstaller.cs'
    test = GAME / 'Tests/PlayMode/StarterPlayTests.cs'
    scripts = {
        installer: install(profile, input_path(installer, profile)),
        test: render(input_path(test, profile), CHECKS=service_checks(profile)),
    }
    for name in template_names(profile):
        template = (TEMPLATES / (name + '.cs.in')).read_text()
        debug = 'debug' in modules and (name != 'DevelopmentAccountInstaller'
                                        or 'cloud' in modules)
        for tag, enabled in [('DEBUG', debug), ('SYNC', 'cloud' in modules),
                             ('PERMANENT', 'entitlements' in modules)]:
            template = re.sub(fr'@{tag}@(.*?)@END{tag}@', r'\1' if enabled else '', template, flags=re.S)
        cloud = '            new CloudSaveInstaller(backend).Install(builder);' if 'cloud' in modules else ''
        folder = EDITOR / 'Platforms' if name == 'ApplyTarget' else GAME / 'Bootstrap'
        scripts[folder / (name + '.cs')] = template.replace('@CLOUD@', cloud).replace(
            '@PLATFORM@', platform).replace('@SWITCH@', TARGETS.get(platform, ''))
    if profile['simulations']:
        scripts[EDITOR / 'Validation/DevelopmentAdapterGuard.cs'] = (TEMPLATES / 'DevelopmentAdapterGuard.cs.in').read_text()
    return scripts


def write_game(project, profile):
    for rel in sorted(set(files(profile))):
        (project / rel).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(input_path(rel, profile), project / rel)
    modules = profile['resolvedModules']
    config = profile['configSource']
    game = project / GAME
    platform = profile['platform']
    game_id = profile['gameId']

    def write(path, content):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content)
        meta = Path(str(path) + '.meta')
        if not meta.exists():
            meta.write_text('fileFormatVersion: 2\nguid: ' + uuid.uuid4().hex + '\n')

    def replace(path, pattern, replacement):
        text, n = re.subn(pattern, lambda _: replacement, path.read_text(), flags=re.M)
        if n != 1:
            raise ValueError('Unexpected template: ' + str(path))
        path.write_text(text)

    replace(project / 'ProjectSettings/ProjectSettings.asset', r'^  productName: .*$', '  productName: ' + json.dumps(profile['displayName'], ensure_ascii=False))
    prepare_platform(project, platform)
    salt = secrets.token_hex(32)
    for suffix in ('App', 'MiniGame'):
        settings = project / f'Assets/Settings/FrameworkSettings_{suffix}.asset'
        replace(settings, '^  gameId: .*$', '  gameId: ' + game_id)
        replace(settings, '^    integritySalt: .*$', '    integritySalt: ' + salt)

    if config != 'none':
        export(project, config)
    else:
        replace(game / 'Scenes/Boot.unity', r'^  configManifest: .*\n', '')
    for path in sorted(game.rglob('*.asmdef')):
        spec = json.loads(path.read_text())
        refs = set(spec['references'])
        if config == 'none':
            refs.discard('HCGF.Config')
        if spec['name'] in ('Game.Bootstrap', 'Game.Tests.PlayMode'):
            refs.update(profile['directAssemblies'])
            refs.add('Game.Core')
        if spec['name'] == 'Game.Features':
            refs.update(a for a in profile['directAssemblies'] if not a.startswith('HCGF.Bootstrap'))
            refs.add('Game.Core')
        spec['references'] = sorted(refs)
        path.write_text(json.dumps(spec, indent=2) + '\n')
    for rel, content in module_scripts(profile).items():
        write(project / rel, content)
    if profile['simulations']:
        (project / EDITOR / 'Validation.meta').write_text(VALIDATION_META)
    summary = ', '.join(modules)
    action = 'Sync to Target Platforms' if platform == 'Shared' else f'Apply {platform} Profile'
    for filename, text in [('README.md', 'Open Assets/Game/Scenes/Boot.unity and press Play. Replace the startup window in GameEntry.cs. LocalAssets serves the startup view and bundled tables. Configure YooAsset before adding external assets. Keep the ID and save salt stable.'),
                           ('README.zh-CN.md', '打开 Assets/Game/Scenes/Boot.unity 并运行。在 GameEntry.cs 替换启动窗口。LocalAssets 提供首屏与内置表，外部资源需配置 YooAsset。保留原游戏 ID 和存档盐。')]:
        lines = ['# ' + profile['displayName'], text, f'Unity 2022.3.62f3 · HCGF → {action} · {config}', summary]
        if config != 'none':
            lines.append('`python3 Sources/ConfigSource/export_configs.py`')
        (project / filename).write_text('\n\n'.join(lines + profile['simulations']) + '\n')
    (project / 'game-profile.json').write_text(json.dumps(profile, indent=2) + '\n')
    validate_files(project)


def service_checks(profile):
    modules = profile['resolvedModules']
    checks = []
    for key, interface in [('economy', 'Template.Economy.IEconomyService'), ('network', 'Network.IHttpService'),
                           ('audio', 'Audio.IAudioService'),
                           ('debug', 'Template.DebugTools.IDebugCommandRegistry'), ('ads', 'Template.Monetization.IMonetizationService'),
                           ('iap', 'Purchases.PurchaseService'), ('account', 'Cloud.AccountSessionCoordinator'),
                           ('cloud', 'Cloud.ICloudSaveCoordinator'), ('remote', 'Config.IRemoteConfigService')]:
        if key in modules:
            checks.append(f'Assert.IsNotNull(scope.Container.Resolve<HCGF.{interface}>());')
    for group, names in [
            (('tables', 'localization'), ('Config.IConfigService', 'Config.ILocalizationService')),
            (('toast', 'flying'), ('Template.UI.IToastService', 'Template.UI.IFlyingRewardService'))]:
        if set(group).intersection(modules):
            for key, name in zip(group, names):
                checks.append(f'Assert.AreEqual({str(key in modules).lower()}, scope.Container.TryResolve<HCGF.{name}>(out _));')
    if 'tables' in modules:
        checks.append('Assert.IsTrue(scope.Container.Resolve<HCGF.Config.IConfigService>().IsLoaded);')
    if 'config' in modules and 'remote' not in modules:
        checks.append('Assert.IsFalse(scope.Container.TryResolve<HCGF.Config.IRemoteConfigService>(out _));')
    if 'remote' in modules and 'config' not in modules:
        checks.append('Assert.IsFalse(scope.Container.TryResolve<HCGF.Config.IConfigService>(out _));')
        checks.append('Assert.IsFalse(scope.Container.TryResolve<HCGF.Config.ILocalizationService>(out _));')
    if 'quests' in modules or 'checkin' in modules:
        for key, service in [('checkin', 'ICheckInService'), ('quests', 'IQuestService')]:
            if key in modules:
                checks.append(f'Assert.AreEqual({str(key in modules).lower()}, scope.Container.TryResolve<HCGF.Template.LiveOps.{service}>(out _));')
    return ''.join('                ' + line + '\n' for line in checks)


def validate_files(project):
    for path in (project / GAME).rglob('*'):
        if path.suffix != '.meta' and not Path(str(path) + '.meta').is_file():
            raise ValueError('Missing game metadata: ' + str(path))
    guids = set()
    for meta in (project / 'Assets').rglob('*.meta'):
        match = re.search(r'^guid: ([a-f0-9]{32})$', meta.read_text(), re.M)
        if not match or match[1] in guids or not meta.with_suffix('').exists():
            raise ValueError('Invalid, duplicate or orphaned metadata: ' + str(meta))
        guids.add(match[1])
    for rel in ['Assets/Game/Scenes/Boot.unity', 'Assets/Game/Data/ConfigManifest.asset', 'ProjectSettings/EditorBuildSettings.asset']:
        if (project / rel).exists():
            for guid in re.findall(r'guid: ([a-f0-9]{32})', (project / rel).read_text()):
                if not guid.startswith('0000000000000000') and guid not in guids:
                    raise ValueError(f'Missing reference {guid} in {rel}')


def generate(destination, profile, token=None):
    require_current_profile(profile)
    target = new_folder(destination)
    current = project_plan(profile['gameId'], profile['requestedModules'], profile['platform'],
                           profile['configSource'], profile['displayName'], profile['generatorVersion'])
    if current != profile:
        raise ValueError('Unknown template version or changed profile')
    expected = preview(profile, target)['token']
    if token is not None and expected != token:
        raise ValueError('Inputs changed. Preview again.')
    with tempfile.TemporaryDirectory(prefix='.hcgf-', dir=target.parent) as tmp:
        stage = Path(tmp) / 'project'
        write_game(stage, profile)
        if expected != preview(profile, target)['token']:
            raise ValueError('Inputs changed while generating. Preview again.')
        publish(stage, target)
    return target
