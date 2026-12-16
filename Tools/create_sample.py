#!/usr/bin/env python3
"""Create a separate playable game from the same sources as the editor samples."""
import argparse
import json
import os
from pathlib import Path
import re
import runpy
import secrets
import shutil
import uuid

ROOT = Path(__file__).resolve().parents[1]
CLASSIC = ROOT / 'Samples/Classic'
GAME = Path('Assets/Game')


def origin(path):
    path = Path(path)
    if path.is_relative_to(GAME) or path.is_relative_to('Sources/ConfigSource/JSON'):
        return CLASSIC / path
    return ROOT / path


TARGETS = {'Android': 'SwitchToAndroidApp', 'iOS': 'SwitchToIosApp',
           'WeChat': 'SwitchToWeChatMiniGame', 'Douyin': 'SwitchToDouyinMiniGame'}
PROFILES = {
    'blank': ('', 'EmptyPresenter', 'BuildEmpty(uiFont)'),
    'levels': ('', 'HomePresenter', ''),
    'merge': ('MergeBoard', 'MergePresenter', 'BuildBoard(uiFont, "Tile Orchard", 4, 4)'),
    'runner': ('RelayRun', 'RelayPresenter', 'BuildBoard(uiFont, "Night Relay", 3, 6)'),
    'idle': ('MillModel', 'MillPresenter', 'BuildBoard(uiFont, "Sun Mill", 3, 1)'),
    'counter': ('CounterModel', 'CounterPresenter', 'BuildCounter(uiFont)'),
}
CHECKS = {
    'blank': 'Assert.IsNotNull(Object.FindObjectOfType<EmptyView>());',
    'levels': 'Assert.IsNotNull(Object.FindObjectOfType<HomeView>());',
    'merge': '''var view = Object.FindObjectOfType<SampleBoardView>();
if (pass == 0) { view.Cells[2].onClick.Invoke(); view.Cells[3].onClick.Invoke(); }
Assert.AreEqual(8, model[3]);
Assert.AreEqual(1, model.Moves);
Assert.IsTrue(view.Status.text.Contains(model.Goal.ToString()));
if (pass == 1)
{
    model.SetGoal(16);
    foreach (var i in new[] { 6, 7, 3, 7 }) view.Cells[i].onClick.Invoke();
    Assert.AreEqual(16, model[7]);
    Assert.IsTrue(model.Solved);
    model.SetGoal(32);
    Assert.IsFalse(model.Solved);
    foreach (var i in new[] { 10, 11, 14, 15, 11, 15, 7, 15 }) view.Cells[i].onClick.Invoke();
    Assert.AreEqual(32, model[15]);
    model.SetGoal(16);
    Assert.IsTrue(model.Solved);
    view.Actions[1].onClick.Invoke();
    Assert.IsFalse(model.Solved);
    StringAssert.Contains("16", view.Status.text);
}''',
    'runner': '''if (pass == 0)
{
    model.Toggle();
    model.Switch(RelayRun.Obstacle(1));
    model.Step();
}
Assert.IsTrue(model.Crashed);
if (pass == 1)
{
    var settings = scope.Container.Resolve<HCGF.Platform.PlatformSettings>();
    var original = settings.mockRewardedResult;
    var delay = settings.mockAdDelaySeconds;
    try
    {
        settings.mockAdDelaySeconds = 0;
        foreach (var result in new[] { HCGF.Platform.AdResult.Dismissed, HCGF.Platform.AdResult.NotReady })
        {
            settings.mockRewardedResult = result;
            var attempt = model.ReviveAsync(scope.Container.Resolve<HCGF.Template.Monetization.IMonetizationService>(), default);
            while (!attempt.Status.IsCompleted() && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsTrue(attempt.Status.IsCompleted());
            Assert.IsFalse(attempt.GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(model.Crashed);
            Assert.IsFalse(model.Revived);
        }
    }
    finally { settings.mockRewardedResult = original; settings.mockAdDelaySeconds = delay; }
    var oldId = model.Id;
    Object.FindObjectOfType<SampleBoardView>().Actions[0].onClick.Invoke();
    Assert.AreNotEqual(oldId, model.Id);
    Assert.IsFalse(model.Crashed);
}''',
    'idle': '''if (pass == 0)
{
    scope.Container.Resolve<HCGF.Core.ITimeService>().SyncServerTime(model.HarvestedAt + 60);
    Assert.IsTrue(scope.Container.Resolve<MillService>().Harvest(true).Succeeded);
}
Assert.AreEqual(2, model.Level);''',
    'counter': '''if (pass == 0) Object.FindObjectOfType<CounterView>().Add.onClick.Invoke();
Assert.AreEqual(1, model.Count.CurrentValue);''',
}


def plan(name, game_id, options, platform='Android'):
    if name not in PROFILES or not re.fullmatch(r'[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+', game_id) or len(game_id) > 96:
        raise ValueError('Choose a game profile and a permanent lowercase identifier such as com.example.orchard.')
    if platform not in TARGETS:
        raise ValueError('Unknown build target')
    kits = set(options)
    if name == 'levels':
        kits.update(('ads', 'economy', 'quests', 'checkin'))
    if name in ('runner', 'idle'):
        kits.add('ads')
    if name == 'idle':
        kits.add('economy')
    if 'iap' in kits or 'cloud' in kits:
        kits.add('account')
    if 'wheel' in kits and name != 'levels':
        raise ValueError('The Spin Wheel recipe requires the Levels game.')
    if kits - {'ads', 'economy', 'checkin', 'quests', 'account', 'cloud', 'iap', 'wheel'}:
        raise ValueError('Unknown optional module')
    return dict(game=name, gameId=game_id, platform=platform, modules=sorted(kits), unity='2022.3.62f3')


def install_cookbook(project, write):
    """Exercise the same code and prefab-binding menu as the first recipe."""
    templates = ROOT / 'Tools/game_templates'
    game = project / 'Assets/Game'
    sample = game / 'Features/SpinWheel'
    (sample / 'Scripts').mkdir(parents=True)
    (sample / 'Prefabs').mkdir()
    blocks = re.findall(r'```csharp\n(.*?)```', (ROOT / 'Docs/FEATURE_COOKBOOK.zh-CN.md').read_text(), re.S)
    for path, code in zip([game / 'Core/Contracts/ISpinWheelService.cs', sample / 'Scripts/SpinWheelFeature.cs',
                           sample / 'Scripts/SpinWheelPopupView.cs'], blocks):
        write(path.relative_to(project), code)

    def replace(path, before, after):
        source = (game / path).read_text()
        if source.count(before) != 1:
            raise ValueError(f'Check recipe insertion point in {path}')
        (game / path).write_text(source.replace(before, after))

    anchor = 'new GameUIInstaller().Install(builder);'
    replace('Bootstrap/GameLifetimeScope.cs', anchor, anchor + '\n' + blocks[3])
    replace('Bootstrap/GameLifetimeScope.cs', 'using Game.Core;', 'using Game.Core;\nusing Game.Features.SpinWheel;')
    replace('Core/Contracts/GameContracts.cs', 'UniTask OpenShopAsync(',
            'UniTask OpenSpinWheelAsync(CancellationToken ct = default);\n        UniTask OpenShopAsync(')
    replace('Bootstrap/GameFlowNavigator.cs', 'public UniTask OpenShopAsync(',
            'public UniTask OpenSpinWheelAsync(CancellationToken ct = default) => '
            '_ui.OpenAsync<Game.Features.SpinWheel.SpinWheelPopupPresenter>(ct).AsUniTask();\n        public UniTask OpenShopAsync(')
    replace('Features/Home/Scripts/HomeView.cs', 'public Button ShopButton;',
            'public Button WheelButton;\n        public Button ShopButton;')
    replace('Features/Home/Scripts/HomePresenter.cs', '            if (View.ShopButton != null)\n',
            '            if (View.WheelButton != null)\n'
            '                View.WheelButton.OnClickAsObservable().Subscribe(_ => _navigator.OpenSpinWheelAsync(OpenToken).Forget()).AddTo(Bindings);\n'
            '            if (View.ShopButton != null)\n')
    replace('Bootstrap/ProceduralSampleAssetService.cs', '            view.ShopButton = CreateButton(',
            '            view.WheelButton = CreateButton(content, "SPIN WHEEL", new Vector2(0, -705), new Color(0.45f, 0.32f, 0.85f), resolvedFont);\n'
            '            view.ShopButton = CreateButton(')
    write(GAME / 'Editor/CookbookPrefab.cs', (templates / 'CookbookPrefab.cs.in').read_text())
    replace('Tests/PlayMode/StarterPlayTests.cs', 'using NUnit.Framework;',
            'using Game.Features.SpinWheel;\nusing HCGF.Template.Economy;\nusing NUnit.Framework;')
    replace('Tests/PlayMode/StarterPlayTests.cs', 'var shutdown = scope.ShutdownAsync();',
            (templates / 'CookbookPlay.cs.in').read_text() + '\n                var shutdown = scope.ShutdownAsync();')


def generate(destination, profile):
    if Path(destination).is_symlink():
        raise ValueError('Refusing a linked destination.')
    if profile != plan(profile['game'], profile['gameId'], profile['modules'], profile['platform']):
        raise ValueError('Invalid profile. Preview the configuration again.')
    target = Path(destination).resolve()
    if target.exists() or not target.parent.is_dir():
        raise ValueError('Choose a new project directory in an existing folder.')
    if ROOT in target.parents and ROOT / 'IsolatedProjects' not in target.parents:
        raise ValueError('Create games outside the source Unity project or under IsolatedProjects.')
    for parent in target.parents:
        if parent != ROOT and (parent / 'ProjectSettings/ProjectVersion.txt').exists():
            raise ValueError('Do not create a nested Unity project.')
    name, game_id, kits = profile['game'], profile['gameId'], profile['modules']
    model, presenter, view = PROFILES[name]
    if name == 'levels':
        source = Path('Sources/ConfigSource')
        discover = runpy.run_path(str(ROOT / source / 'export_configs.py'))['inputs']
        mode, inputs = discover(CLASSIC / source)
        include_luban = (ROOT / source / 'Luban/luban_input.py').is_file()
        if mode == 'excel' and not include_luban:
            raise ValueError('Excel mode requires the bundled adapter')
    target.mkdir()

    def write(path, content):
        file = target / path
        file.parent.mkdir(exist_ok=True, parents=True)
        file.write_text(content)
        meta = Path(str(file) + '.meta')
        if str(path).startswith('Assets/') and not meta.exists():
            original = Path(str(origin(path)) + '.meta')
            if original.exists():
                shutil.copy2(original, meta)
            else:
                meta.write_text('fileFormatVersion: 2\nguid: ' + uuid.uuid4().hex + '\n')

    def copy(path):
        src = origin(path)
        if src.is_symlink() or (src.is_dir() and any(f.is_symlink() for f in src.rglob('*'))):
            raise ValueError('Refusing linked input ' + str(path))
        dest = target / path
        dest.parent.mkdir(exist_ok=True, parents=True)
        if src.is_dir():
            shutil.copytree(src, dest)
        else:
            shutil.copy2(src, dest)
        if Path(str(src) + '.meta').is_file():
            shutil.copy2(str(src) + '.meta', str(dest) + '.meta')

    def runtime(path):
        text = (origin(path)).read_text()
        if not text.startswith('#if UNITY_EDITOR\n') or not text.rstrip().endswith('#endif'):
            raise ValueError('Expected editor sample wrapper: ' + str(path))
        write(path, text.split('\n', 1)[1].rstrip()[:-len('#endif')])

    for file in ['ProjectSettings', 'Packages/manifest.json', 'Packages/packages-lock.json',
                 'Packages/com.hcgf.framework', 'Assets/Packages', 'Assets/packages.config',
                 'Assets/NuGet.config', 'Assets/link.xml', 'Assets/Game/Scenes/Boot.unity',
                 'Assets/Game/Art/Fonts', 'Assets/Game/Bootstrap/StarterViewLayout.cs', 'Assets/Game/Bootstrap/StarterDiagnostics.cs',
                 'Assets/Game/Tests/PlayMode/IsolatedGameTest.cs', 'Assets/Game/Editor/StarterPrefabMenu.cs',
                 'Assets/Editor/HCGF.Project.Editor.asmdef', 'Assets/Editor.meta', 'Assets/Editor/Platforms.meta',
                 'LICENSE', '.gitignore']:
        copy(file)
    ps = target / 'ProjectSettings/ProjectSettings.asset'
    ps.write_text(re.sub(r'^  productName: .*$', '  productName: ' + game_id, ps.read_text(), flags=re.M))
    salt = secrets.token_hex(32)
    for suffix in ('App', 'MiniGame'):
        path = Path('Assets/Settings/FrameworkSettings_' + suffix + '.asset')
        settings = (origin(path)).read_text()
        for key, value in [('gameId', game_id), ('integritySalt', salt)]:
            settings, count = re.subn(r'^( +)' + key + r':.*$', r'\g<1>' + key + ': ' + value, settings, flags=re.M)
            if count != 1:
                raise ValueError('Unexpected settings schema for ' + key)
        write(path, settings)

    ns = {'blank': 'Empty', 'counter': 'Counter', 'levels': 'Home'}.get(name, 'Samples')
    if name == 'levels':
        for path in ['Core', 'Features', 'Data']:
            copy(GAME / path)
        for path in sorted((CLASSIC / GAME / 'Bootstrap').glob('*.cs')):
            if path.name not in ('StarterViewLayout.cs', 'GameLifetimeScope.cs', 'StarterDiagnostics.cs'):
                copy(path.relative_to(CLASSIC))
        copy('Assets/Editor/Config/ConfigManifestRefreshTool.cs')
        copy('Assets/Editor/Config.meta')
        copy(source / 'export_configs.py')
        if include_luban:
            for file in ('prepare_excel.py', 'Luban/luban_input.py', 'Luban/Tools', 'Luban/luban.conf'):
                copy(source / file)
        for path in inputs:
            copy(source / path)
    elif name == 'blank':
        for path in ('Bootstrap/EmptyLayout.cs', 'Features/Empty/Scripts/EmptyView.cs'):
            write(GAME / path, (ROOT / 'Tools/game_templates' / (Path(path).name + '.in')).read_text())
    else:
        runtime(GAME / 'Bootstrap' / ('CounterLayout.cs' if name == 'counter' else 'BoardLayout.cs'))
        for script in ([model, presenter, 'CounterView'] if name == 'counter' else [model, 'SampleBoardView']):
            runtime(GAME / 'Features' / ns / 'Scripts' / (script + '.cs'))

    installs, modules = [], []
    if 'ads' in kits:
        modules.append('Monetization')
        installs += ['builder.Register<HCGF.Config.RemoteConfigService>(Lifetime.Singleton).As<HCGF.Config.IRemoteConfigService>();',
                     'new HCGF.Template.Monetization.MonetizationInstaller().Install(builder);']
    if 'economy' in kits:
        modules.append('Economy')
        installs.append('new HCGF.Template.Economy.EconomyInstaller().Install(builder);')
    if 'checkin' in kits or 'quests' in kits:
        modules.append('LiveOps')
        for key, installer in [('checkin', 'CheckIn'), ('quests', 'Quest')]:
            if key in kits:
                installs.append(f'new HCGF.Template.LiveOps.{installer}Installer().Install(builder);')
    if name == 'idle':
        installs.append('builder.Register<MillService>(Lifetime.Singleton);')
    if name == 'levels':
        installs.clear()
        modules.extend(['UI', 'Debug'])
    extra_sources = []
    if 'account' in kits:
        if name != 'levels':
            modules.append('Debug')
            installs.append('new HCGF.Template.DebugTools.DebugToolsInstaller().Install(builder);')
        extra_sources.append('DevelopmentAccountInstaller')
        installs.extend([
                         '#if UNITY_EDITOR || DEVELOPMENT_BUILD',
                         'new DevelopmentAccountInstaller().Install(builder);'])
        if 'iap' in kits:
            if 'ads' not in kits:
                copy('Assets/Template/Modules/Monetization/Entitlements')
            extra_sources.append('DevelopmentStoreInstaller')
            installs.append('new DevelopmentStoreInstaller().Install(builder);')
        installs.extend(['#else', 'throw new System.InvalidOperationException("Replace the development adapters before release.");', '#endif'])
    for module in modules:
        copy('Assets/Template/Modules/' + module)

    def assembly(path, references):
        spec = json.loads((origin(path)).read_text())
        spec['references'] = sorted(set(references))
        write(path, json.dumps(spec, indent=2) + '\n')
    common = ['HCGF.Core', 'HCGF.UI', 'HCGF.Save', 'UniTask', 'VContainer', 'R3.Unity', 'UnityEngine.UI']
    features = common + ['HCGF.Template.' + m for m in modules]
    if name != 'levels':
        assembly(GAME / 'Features/Game.Features.asmdef', features)
    bootstrap = features + ['Game.Features', 'HCGF.Assets', 'HCGF.Bootstrap', 'HCGF.Bootstrap.Preset',
                            'HCGF.Platform', 'HCGF.Config', 'HCGF.Session']
    if name == 'levels':
        bootstrap = json.loads((CLASSIC / GAME / 'Bootstrap/Game.Bootstrap.asmdef').read_text())['references']
    if 'account' in kits:
        bootstrap.extend(['HCGF.Cloud', 'HCGF.Network'])
    if 'iap' in kits:
        bootstrap.append('HCGF.Purchases')
    if 'ads' in kits or 'iap' in kits:
        bootstrap.append('HCGF.Template.Entitlements')
    assembly(GAME / 'Bootstrap/Game.Bootstrap.asmdef', bootstrap)
    editor_refs = ['Game.Core', 'Game.Features', 'UniTask'] if name == 'levels' else []
    assembly(GAME / 'Editor/Game.Editor.asmdef', editor_refs + ['HCGF.Editor', 'Game.Bootstrap', 'HCGF.UI', 'HCGF.Bootstrap',
                                                  'HCGF.Bootstrap.Preset', 'UnityEngine.UI', 'VContainer'])
    assembly(GAME / 'Tests/PlayMode/Game.Tests.PlayMode.asmdef', bootstrap + ['Game.Bootstrap','UnityEngine.TestRunner'])
    fields = setup = ''
    if name == 'merge':
        fields = '        public enum MergeGoal { Sixteen = 16, ThirtyTwo = 32 }\n        [SerializeField, Tooltip("Win on 16 or 32. A saved 32 still wins at 16.")] private MergeGoal goal = MergeGoal.ThirtyTwo;'
        setup = '            builder.RegisterBuildCallback(r => r.Resolve<MergeBoard>().SetGoal((int)goal));'
    def indent(lines, n):
        return '\n'.join(' ' * n + line for line in lines)
    checks = CHECKS[name]
    if 'iap' in kits:
        checks += """
var purchases = scope.Container.Resolve<HCGF.Purchases.PurchaseService>();
var modelState = scope.Container.Resolve<HCGF.Template.Monetization.MonetizationModel>();
if (pass == 0)
{
    var order = purchases.PurchaseAsync("remove_ads");
    while (!order.Status.IsCompleted() && Time.realtimeSinceStartup < end) yield return null;
    Assert.IsTrue(order.Status.IsCompleted());
    Assert.IsTrue(order.GetAwaiter().GetResult().Succeeded);
}
purchases.AcceptNewPurchases = false;
Assert.IsTrue(purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
Assert.IsTrue(modelState.HasNoAds.CurrentValue);
Assert.AreEqual(1, modelState.TotalPurchases);"""
    if 'cloud' in kits:
        checks += """
var context = scope.Container.Resolve<HCGF.Cloud.AccountSessionCoordinator>().CaptureRequest();
var cloud = scope.Container.Resolve<HCGF.Cloud.ICloudSaveCoordinator>();
var sync = cloud.SyncAsync(context);
while (!sync.Status.IsCompleted() && Time.realtimeSinceStartup < end) yield return null;
Assert.IsTrue(sync.Status.IsCompleted());
Assert.AreEqual(HCGF.Cloud.CloudSyncStatus.Synchronized, sync.GetAwaiter().GetResult().Status);"""
    platform = profile['platform']
    values = dict(PLATFORM=platform, SWITCH=TARGETS[platform], NAME=name, NAMESPACE=ns, MODEL=model, PRESENTER=presenter, VIEW=view, FIELDS=fields,
                  ADS=str('ads' in kits).lower(), INSTALL=indent(installs, 12), SETUP=setup,
                  CLOUD='            new CloudSaveInstaller(backend).Install(builder);' if 'cloud' in kits else '',
                  ASSERT=indent(checks.splitlines(), 16))
    sources = ['Tests/PlayMode/StarterPlayTests.cs']
    apply = (ROOT / 'Tools/game_templates/ApplyTarget.cs.in').read_text()
    write(Path('Assets/Editor/Platforms/ApplyTarget.cs'), apply.replace('@PLATFORM@', platform).replace('@SWITCH@', TARGETS[platform]))
    if name == 'levels':
        path = GAME / 'Bootstrap/GameLifetimeScope.cs'
        text = (origin(path)).read_text()
        anchor = '            new GameFeatureInstaller().Install(builder);'
        if text.count(anchor) != 1:
            raise ValueError('Check the level-game installation point')
        write(path, text.replace(anchor, anchor + '\n' + values['INSTALL']))
    else:
        sources.extend(['Bootstrap/GameLifetimeScope.cs', 'Bootstrap/StarterAssets.cs'])
    for path in sources + ['Bootstrap/' + module + '.cs' for module in extra_sources]:
        text = (ROOT / 'Tools/game_templates' / (Path(path).name + '.in')).read_text()
        if not model:
            text = text.replace('            builder.RegisterSaveable<@MODEL@>();\n', '')
            text = text.replace('                var model = scope.Container.Resolve<@MODEL@>();\n', '')
        write(GAME / path, re.sub(r'@([A-Z]+)@', lambda match: values[match.group(1)], text))
    edit = model or ('HomePresenter' if name == 'levels' else 'EmptyView')
    write('README.md', f'# {game_id}\n\nUnity 2022.3.62f3. Open Assets/Game/Scenes/Boot.unity and press Play.\n'
          f'Edit Assets/Game/Features/{ns}/Scripts/{edit}.cs. Run StarterPlayTests to verify reload.\n'
          f'Once build support is ready, choose HCGF → Apply {platform} Profile. Install mini-game SDKs separately.\n'
          'Keep the game ID and save integrity salt stable. Replace simulated accounts, cloud and purchases before release.\n')
    write('README.zh-CN.md', f'# {game_id}\n\n用 Unity 2022.3.62f3 打开 Assets/Game/Scenes/Boot.unity，点击 Play。\n'
          f'玩法代码在 Assets/Game/Features/{ns}/Scripts/{edit}.cs。运行 StarterPlayTests 验证重启。\n'
          f'准备好目标模块后选择 HCGF → Apply {platform} Profile。小游戏 SDK 必须分工程安装。\n'
          '保持游戏 ID 和存档校验盐不变。账号、云存档和支付为本地模拟，发布前替换为正式适配器。\n')
    if 'wheel' in kits:
        install_cookbook(target, write)
        for file, instructions in [('README.md', 'With Boot open, choose HCGF → Starter → Create Spin Wheel Prefab and save Boot before playing.'),
                                   ('README.zh-CN.md', '首次运行前打开 Boot，选择 HCGF → Starter → Create Spin Wheel Prefab 并保存场景。')]:
            with (target / file).open('a') as readme:
                readme.write('\n' + instructions + '\n')
    write('game-profile.json', json.dumps(profile, indent=2) + '\n')
    return target


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('game', choices=PROFILES)
    cli.add_argument('game_id')
    cli.add_argument('destination', type=Path, nargs='?')
    cli.add_argument('--editor-output', action='store_true')
    cli.add_argument('--module', action='append', default=[])
    cli.add_argument('--platform', choices=TARGETS, default='Android')
    cli.add_argument('--preview', action='store_true')
    args = cli.parse_args()
    try:
        selection = plan(args.game, args.game_id, args.module, args.platform)
        if not args.preview:
            dest = args.destination
            if args.editor_output and os.environ.get('HCGF_NEW_GAME'):
                dest = Path(os.environ['HCGF_NEW_GAME'])
            if dest is None:
                cli.error('Set a new project directory.')
            generate(dest, selection)
        print(json.dumps(selection))
    except (ValueError, OSError) as error:
        cli.error(str(error))


if __name__ == '__main__':
    main()
