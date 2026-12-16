#!/usr/bin/env python3
"""Create an independent neutral Unity project. Old positional starter names use v1."""
import argparse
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

from game_plan import ROOT, CATALOG, TARGETS, destination as new_folder, preflight, project_plan

GAME = Path('Assets/Game')
EDITOR = Path('Assets/Editor')
SOURCE = Path('Sources/ConfigSource')
TEMPLATES = ROOT / 'Tools/game_templates'


def plan(*args, **kwargs):
    # Public v1 Python compatibility. v2 callers use project_plan.
    from create_sample import plan as legacy
    return legacy(*args, **kwargs)


def inputs(p):
    yield from map(Path, ['ProjectSettings', 'Packages/manifest.json', 'Packages/packages-lock.json',
                          'Packages/com.hcgf.framework', 'Assets/Packages', 'Assets/packages.config',
                          'Assets/NuGet.config', 'Assets/link.xml', 'LICENSE', '.gitignore',
                          'Assets/Settings/FrameworkSettings_App.asset', 'Assets/Settings/FrameworkSettings_MiniGame.asset'])
    yield EDITOR / 'HCGF.Project.Editor.asmdef'
    yield EDITOR / 'Platforms.meta'
    if p['platform'] == 'Shared':
        yield EDITOR / 'Platforms/PlatformSyncWindow.cs'
    for item in ['Scenes/Boot.unity', 'Art/Fonts', 'Features/Startup', 'Features/Game.Features.asmdef',
                 'Bootstrap/GameLifetimeScope.cs', 'Bootstrap/GameEntry.cs', 'Bootstrap/LocalAssets.cs',
                 'Bootstrap/Game.Bootstrap.asmdef', 'Bootstrap/SelectionInstaller.cs',
                 'Tests/PlayMode/Game.Tests.PlayMode.asmdef',
                 'Tests/PlayMode/StarterPlayTests.cs', 'Tests/PlayMode/IsolatedGameTest.cs']:
        yield GAME / item
    for kit in p['kits']:
        yield Path('Assets/Template/Modules') / kit
    if p['configSource'] != 'none':
        yield EDITOR / 'Config/ConfigManifestRefreshTool.cs'
        for item in ['Core/Game.Core.asmdef', 'Bootstrap/GameConfigBootStep.cs', 'Bootstrap/StartupMessage.cs',
                     'Data/ConfigManifest.asset.meta',
                     'Core/Configs/Generated/ConfigManifest.cs.meta']:
            yield GAME / item
        for item in ['JSON', 'export_configs.py', 'registration.enabled']:
            yield SOURCE / item
        if p['configSource'] == 'excel':
            for item in ['prepare_excel.py', 'Luban/Tools', 'Luban/luban_input.py', 'Luban/luban.conf']:
                yield SOURCE / item


def files(profile):
    for rel in inputs(profile):
        path = ROOT / rel
        if not path.exists() or path.resolve() != path:
            raise ValueError('Missing or linked input: ' + str(rel))
        candidates = path.rglob('*') if path.is_dir() else [path]
        for child in candidates:
            if child.is_symlink():
                raise ValueError('Linked input: ' + str(child))
            if child.is_file() and child.name not in ('.gitkeep', '.DS_Store') and '__pycache__' not in child.parts:
                yield child.relative_to(ROOT)
        if not rel.is_relative_to('Assets'):
            continue
        for entry in [rel, *rel.parents]:
            if entry == Path('Assets'):
                break
            meta = Path(str(entry) + '.meta')
            if (ROOT / meta).is_file():
                if (ROOT / meta).is_symlink():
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
    for f in [CATALOG, Path(__file__).resolve(), ROOT / 'Tools/game_plan.py', *templates, *(ROOT / r for r in paths)]:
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


def install(p):
    enabled = p['resolvedModules']
    rows = {m['id']: m for m in json.loads(CATALOG.read_text())['modules']}
    statements = []
    if 'remote' in enabled and 'config' not in enabled:
        statements.append('builder.Register<HCGF.Config.RemoteConfigService>(Lifetime.Singleton).As<HCGF.Config.IRemoteConfigService>();')
    for key in enabled:
        installer = rows[key].get('installer')
        if not installer:
            continue
        args = 'Settings.network' if key == 'network' else ''
        statement = f'new {installer}({args}).Install(builder);'
        if key in ('account', 'iap'):
            statement = '#if UNITY_EDITOR || DEVELOPMENT_BUILD\n            ' + statement + '\n            #endif'
        statements.append(statement)
        if key == 'config':
            statements.append('GameConfigBootStep.Register(builder, configManifest);')
    code = (ROOT / GAME / 'Bootstrap/SelectionInstaller.cs').read_text()
    code = code.replace('EnableAds = false', 'EnableAds = ' + str('ads' in enabled).lower())
    if 'config' not in enabled:
        code = re.sub(r'        \[SerializeField\].*\n', '', code).replace('configManifest.ResolveByLocation(location)', 'null')
    anchor = '            new HCGF.Config.ConfigInstaller().Install(builder);\n            GameConfigBootStep.Register(builder, configManifest);\n'
    if code.count(anchor) != 1:
        raise ValueError('Check the neutral installation template')
    return code.replace(anchor, ''.join('            ' + x + '\n' for x in statements))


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


def prepare_platform(project, platform):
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


def write_game(project, profile):
    for rel in sorted(set(files(profile))):
        (project / rel).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(ROOT / rel, project / rel)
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
        write(game / 'Bootstrap/StartupMessage.cs', '''namespace Game.Bootstrap
{
    public sealed class StartupMessage
    {
        public string Read() => "Framework ready";
    }
}
''')
    for path in sorted(game.rglob('*.asmdef')):
        spec = json.loads(path.read_text())
        refs = set(spec['references'])
        if config == 'none':
            refs.difference_update(['HCGF.Config', 'Game.Core'])
        if spec['name'] in ('Game.Bootstrap', 'Game.Tests.PlayMode'):
            refs.update(profile['directAssemblies'])
            if config != 'none':
                refs.add('Game.Core')
        if spec['name'] == 'Game.Features':
            refs.update(a for a in profile['directAssemblies'] if not a.startswith('HCGF.Bootstrap'))
            if config != 'none':
                refs.add('Game.Core')
        spec['references'] = sorted(refs)
        path.write_text(json.dumps(spec, indent=2) + '\n')
    write(game / 'Bootstrap/SelectionInstaller.cs', install(profile))
    for name in template_names(profile):
        source = (TEMPLATES / (name + '.cs.in')).read_text()
        cloud = '            new CloudSaveInstaller(backend).Install(builder);' if 'cloud' in modules else ''
        source = source.replace('@CLOUD@', cloud).replace('@PLATFORM@', platform).replace('@SWITCH@', TARGETS.get(platform, ''))
        folder = project / EDITOR / 'Platforms' if name == 'ApplyTarget' else game / 'Bootstrap'
        write(folder / (name + '.cs'), source)
    if profile['simulations']:
        (project / EDITOR / 'Validation.meta').write_text(
            'fileFormatVersion: 2\nguid: 43a49f53d5a64cc685f4203b1eb583de\nfolderAsset: yes\n')
        write(project / EDITOR / 'Validation/DevelopmentAdapterGuard.cs', (TEMPLATES / 'DevelopmentAdapterGuard.cs.in').read_text())
    test = game / 'Tests/PlayMode/StarterPlayTests.cs'
    checks = service_checks(modules)
    replace(test, '^                var shutdown = scope.ShutdownAsync\\(\\);$', checks + '                var shutdown = scope.ShutdownAsync();')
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


def service_checks(modules):
    checks = []
    for key, interface in [('economy', 'Template.Economy.IEconomyService'), ('network', 'Network.IHttpService'),
                           ('audio', 'Audio.IAudioService'), ('feedback', 'Template.UI.IToastService'),
                           ('debug', 'Template.DebugTools.IDebugCommandRegistry'), ('ads', 'Template.Monetization.IMonetizationService'),
                           ('iap', 'Purchases.PurchaseService'), ('account', 'Cloud.AccountSessionCoordinator'),
                           ('cloud', 'Cloud.ICloudSaveCoordinator'), ('remote', 'Config.IRemoteConfigService')]:
        if key in modules:
            checks.append(f'Assert.IsNotNull(scope.Container.Resolve<HCGF.{interface}>());')
    if 'config' in modules:
        checks.append('Assert.IsTrue(scope.Container.Resolve<HCGF.Config.IConfigService>().IsLoaded);')
    if 'quests' in modules or 'checkin' in modules:
        for key, service in [('checkin', 'ICheckInService'), ('quests', 'IQuestService')]:
            checks.append(f'Assert.AreEqual({str(key in modules).lower()}, scope.Container.TryResolve<HCGF.Template.LiveOps.{service}>(out _));')
    return ''.join('                ' + line + '\n' for line in checks)


def validate_files(project):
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
    if 'schemaVersion' not in profile:
        from create_sample import generate as legacy
        return legacy(destination, profile)
    target = new_folder(destination)
    current = project_plan(profile['gameId'], profile['requestedModules'], profile['platform'],
                           profile['configSource'], profile['displayName'])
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


def main():
    if len(sys.argv) > 1 and sys.argv[1] in ('blank', 'levels', 'merge', 'counter', 'runner', 'idle'):
        from create_sample import main as legacy
        return legacy()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--id')
    parser.add_argument('--name')
    parser.add_argument('--output', type=Path)
    parser.add_argument('--platform', default='Android', choices=TARGETS)
    parser.add_argument('--config', default='json', choices=['json', 'excel', 'none'])
    parser.add_argument('--module', action='append', default=[])
    parser.add_argument('--preview', action='store_true')
    parser.add_argument('--editor', action='store_true')
    parser.add_argument('--resolve', action='store_true')
    args = parser.parse_args()
    try:
        token = None
        if args.editor:
            request = json.loads(os.environ['HCGF_REQUEST'])
            args.id, args.name, args.output = request['id'], request['name'], request['output']
            args.platform, args.config, args.module = request['platform'], request['config'], request['modules']
            token = request.get('token')
            if not args.preview and not args.resolve and not token:
                raise ValueError('Preview before creating')
        if not args.id or not args.output:
            parser.error('Provide --id and --output')
        profile = project_plan(args.id, args.module, args.platform, args.config, args.name)
        if args.resolve:
            print(json.dumps(profile))
            return
        target = new_folder(args.output)
        if args.preview:
            print(json.dumps(preview(profile, target)))
        else:
            generate(target, profile, token)
            print(json.dumps(profile))
    except (ValueError, OSError, KeyError, subprocess.TimeoutExpired) as error:
        parser.error(str(error))


if __name__ == '__main__':
    main()
