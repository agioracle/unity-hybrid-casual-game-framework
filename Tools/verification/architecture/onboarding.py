"""Exercise the shipped cookbook in disposable, wizard-initialized games only."""
import json
import re
import shutil
import subprocess
import sys
from textwrap import indent
import xml.etree.ElementTree as ET

from common.project_files import inventory
from verification.architecture.score import replace, GAME, TESTS, SCOPE, LOADER
from verification.common.reports import asset_result, digest, test_result
from verification.common.unity import ROOT

FIXTURES = ROOT / 'Tools/tests/fixtures'


def blocks(root):
    def read(suffix):
        return re.findall(r'```csharp\n(.*?)```', (root / f'Docs/FEATURE_COOKBOOK{suffix}.md').read_text(), re.S)
    code = read('')
    if len(code) < 11 or code[:11] != read('.zh-CN')[:11]:
        raise ValueError('Expected matching bilingual score and reward examples')
    return code[:11]


def edit(path, anchor, replacement):
    path.write_text(replace(path.read_text(), anchor, replacement))


def transfer(project):
    anchor = 'public readonly List<string> Writes'
    edit(project / TESTS / 'IsolatedGameTest.cs', anchor, (FIXTURES / 'SaveTransfer.cs.in').read_text() + anchor)


def manage(project, options):
    cmd = [sys.executable, '-B', 'Tools/manage_modules.py']
    for option in options:
        cmd.extend(['--add', option])
    plan = json.loads(subprocess.check_output(cmd, cwd=project, timeout=120))
    subprocess.check_output(cmd + ['--apply', plan['token']], cwd=project, timeout=120)
    if not set(options) <= set(json.loads((project / 'game-profile.json').read_text())['resolvedModules']):
        raise ValueError('Requested modules missing after installation')


def install(project):
    if (project / 'Samples').exists():
        (project / 'Samples').rename(project.parent / 'unused-samples')
    score, view, _, loader, branch, registration, _, reward, fields, extended, fault = blocks(project)
    feature = project / GAME / 'Features/Score'
    folder = feature / 'Scripts'
    folder.mkdir(parents=True)
    (feature / 'Prefabs').mkdir()
    assembly = feature.parent / 'Game.Features.asmdef'
    spec = json.loads(assembly.read_text())
    if 'HCGF.Save' not in spec['references']:
        spec['references'].append('HCGF.Save')
        assembly.write_text(json.dumps(spec, indent=2))
    view = replace(view, '        public Button AddButton', indent(fields, '        ') + '        public Button AddButton')
    for name, code in [('SessionScore', score), ('ScoreView', view), ('ScorePresenter', extended), ('ScoreReward', reward)]:
        (folder / (name + '.cs')).write_text(code)
    edit(project / LOADER, 'private readonly Func<string', loader + 'private readonly Func<string')
    anchor = 'if (IsInitialized && !_disposed && typeof(T) == typeof(TextAsset)'
    edit(project / LOADER, anchor, branch + anchor)
    entry = project / GAME / 'Bootstrap/GameEntry.cs'
    for path in (project / SCOPE, entry):
        edit(path, 'using Game.Features.Startup;', 'using Game.Features.Startup;\nusing Game.Features.Score;')
    edit(project / SCOPE, 'private Font uiFont;', 'private Font uiFont;\n        [SerializeField] private GameObject scorePrefab;')
    edit(project / SCOPE, 'ResolveTable),', 'ResolveTable).WithScore(scorePrefab),')
    edit(project / SCOPE, 'InstallSelection(builder);', 'InstallSelection(builder);\n' + registration)
    startup = next(line for line in entry.read_text().splitlines() if 'await _ui.OpenAsync' in line)
    edit(entry, startup, startup + '\n            await _ui.OpenAsync<ScorePresenter>(ct);')
    editor = project / 'Assets/RewardSetup/Editor'
    editor.mkdir(parents=True)
    (editor / 'ScoreSetup.cs').write_text((FIXTURES / 'ScoreSetup.cs.in').read_text())
    transfer(project)
    (project / TESTS / 'ScoreRecoveryTests.cs').write_text(fault)
    (project / TESTS / 'RewardProbe.cs').write_text((FIXTURES / 'RewardProbe.cs.in').read_text())


def unity_case(project, logs, launch, record, name, method, marker=None, negative=False, mode='PlayMode'):
    xml = logs / (name + '.xml')
    full = 'Game.Tests.PlayMode.' + method if mode == 'PlayMode' else method
    code = launch(project, name, ['-runTests', '-testPlatform', mode, '-testFilter', full, '-testResults', str(xml)])
    report = test_result(xml, code)
    root = ET.parse(xml).getroot()
    cases = list(root.iter('test-case'))
    expected = 'Failed' if negative else 'Passed'
    statuses = ('Failed', 'Failed(Child)') if negative else ('Passed',)
    if (root.tag != 'test-run' or root.get('result') not in statuses or report.get('total') != 1 or
            report.get('passed') != int(not negative) or report.get('failed') != int(negative) or
            report.get('skipped') != 0 or len(cases) != 1 or cases[0].get('fullname') != full or
            cases[0].get('result') != expected):
        raise ValueError('Missing or inconsistent Unity test result: ' + name)
    case = cases[0]
    if negative:
        message = case.findtext('failure/message', '')
        if (code != 2 or 'Failed to resolve Game.Features.Score.ScorePresenter' not in message or
                'No such registration of type: Game.Features.Score.ScoreReward' not in message or
                'Game.Bootstrap.GameEntry.OnBootCompletedAsync' not in case.findtext('failure/stack-trace', '')):
            raise ValueError('Missing expected ScoreReward registration diagnostic')
        record(name, 'Passed', expectedFailure='No such registration: ScoreReward')
    else:
        if marker and case.findtext('output', '').splitlines().count(marker) != 1:
            raise ValueError('Missing ' + marker)
        record(name, **report)
    return xml


def walkthrough(initialize, logs, launch, record):
    for config in ('json', 'none'):
        prefix = 'reward-' + config
        project = initialize(prefix, config, [])
        install(project)
        name = prefix + '-wire'
        code = launch(project, name, ['-quit', '-executeMethod', 'ScoreSetup.Run'])
        if code or 'HCGF Score wired' not in (logs / (name + '.log')).read_text(errors='replace'):
            raise ValueError('Score prefab wiring failed: ' + name)
        record(name, 'Passed')

        def probe(step, method='ClaimOnce', **kwargs):
            unity_case(project, logs, launch, record, prefix + '-' + step, 'RewardProbe.' + method, **kwargs)

        probe('omitted', negative=True)
        edit(project / SCOPE, 'InstallSelection(builder);', 'InstallSelection(builder);\n            builder.RegisterSaveable<ScoreReward>();')
        name = prefix + '-assets'
        code = launch(project, name, ['-quit', '-executeMethod',
                                      'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch'])
        record(name, **asset_result(logs / (name + '.log'), code))
        unity_case(project, logs, launch, record, prefix + '-recovery', 'ScoreRecoveryTests.LostAck')
        probe('open', 'AutoRecoverOpenWindow')
        probe('first', marker='HCGF committed gift')
        protected = ['Assets/Game/Features/Score', str(SCOPE), str(LOADER), 'Assets/Game/Bootstrap/GameEntry.cs',
                     'Assets/Game/Scenes/Boot.unity', 'Assets/Settings', 'isolated-test-save.json']
        before = inventory(project, protected)
        manage(project, ['ads'])
        if before != inventory(project, protected):
            raise ValueError('Module addition modified customized game content')
        probe('cold', marker='HCGF restored gift')
        unity_case(project, logs, launch, record, prefix + '-starter', 'StarterPlayTests.BootInteractAndReload')


def upgrade_copy(host, guest, output, logs, record, protected, historical):
    """Run the actual candidate CLI. The initialized games no longer contain the host templates."""
    cmd = [sys.executable, '-B', 'Tools/upgrade_game.py', str(guest), '--cloud']

    def run(*flags):
        result = subprocess.run([*cmd, *flags], cwd=host, capture_output=True, text=True, timeout=180)
        if result.returncode:
            raise ValueError(result.stderr.strip())
        return json.loads(result.stdout)

    # aaecb25 links to a separate Samples project. Check refusal before modeling a
    # maintainer's explicit README edit in this disposable fixture only.
    if historical and '[Samples/](Samples/README.md)' in (guest / 'README.md').read_text():
        try:
            run()
        except ValueError as error:
            if 'README.md -> Samples/README.md' not in str(error):
                raise
        else:
            raise ValueError('Expected refusal of newly broken Samples links')
        changes = []
        for path in [*guest.glob('README*.md'), *(guest / 'Docs').glob('*.md')]:
            text = path.read_text()
            fixed = re.sub(r'\[([^]\n]+)\]\((?:\.\./)?((?:Samples/|\.github/workflows/)[^)]+)\)',
                           r'\1 (`\2`)', text)
            if fixed != text:
                path.write_text(fixed)
                changes.append(path.relative_to(guest).as_posix())
        record('historical-document-repair', 'Passed', manualChanges=sorted(changes))
    before = inventory(guest, protected)
    preview = run('--compatibility')
    if not preview['supported'] or not preview['readOnly'] or not preview['preview'] or output.exists():
        raise ValueError('Expected read-only same-generator preview')
    plan = run('--output', str(output))
    fields = ('changes', 'profile', 'threeWay', 'existingBrokenLinks', 'excluded')
    if plan['preview'] or any(preview[k] != plan[k] for k in fields):
        raise ValueError('Upgrade disagreed with preview')
    if plan['profile'] != json.loads((output / 'game-profile.json').read_text()):
        raise ValueError('Upgrade did not publish the expected profile')
    (logs / 'upgrade-plan.json').write_text(json.dumps({k: v for k, v in plan.items() if k != 'profile'}, indent=2))
    record('candidate-upgrade', 'Passed', toolSha256=digest(host / 'Tools/upgrade_game.py'))
    return before


def check_confirmation(xml):
    lines = ET.parse(xml).findtext('.//test-case/output', '').splitlines()
    events = ('HCGF dispatched order', 'HCGF confirmation lost', 'HCGF recovered confirmation',
              'HCGF second boot ready', 'HCGF idempotent recovery')
    if [line for line in lines if line in events] != list(events):
        raise ValueError('Expected one dispatch and one recovery before the second Boot completed')


def upgrade_paths(host, initialize, logs, launch, record, historical):
    from verification.architecture import composition
    from verification.common.workspace import copy_cache

    direct = initialize('direct', *composition.PROFILES['hybrid'])
    guest = initialize('guest', 'json', ['ads'])
    method = 'StarterPlayTests.BootInteractAndReload'
    starter = TESTS / 'StarterPlayTests.cs'
    anchor = 'var shutdown = scope.ShutdownAsync();'
    save = 'isolated-test-save.json'
    # Real game-owned model, separate from any generated installer.
    model = GAME / 'Bootstrap/ScoreReward.cs'
    (guest / model).write_text(blocks(direct)[7])
    edit(guest / SCOPE, 'InstallSelection(builder);',
         'InstallSelection(builder);\n            builder.RegisterSaveable<Game.Features.Score.ScoreReward>();')
    transfer(guest)
    original = (guest / starter).read_bytes()
    edit(guest / starter, anchor, """
                var reward = scope.Container.Resolve<Game.Features.Score.ScoreReward>();
                Assert.IsTrue(scope.Container.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope.OwnerId.StartsWith("guest:"));
                if (pass == 0)
                    Assert.IsTrue(reward.Claim(scope.Container.Resolve<HCGF.Save.ISaveService>(), default).Succeeded);
                Assert.AreEqual(10, reward.Coins);
                Storage.Export();
                """ + anchor)
    unity_case(guest, logs, launch, record, 'guest-progress', method)
    (guest / starter).write_bytes(original)
    upgraded = guest.parent / 'upgraded'
    protected = [save, str(model), str(SCOPE), 'Assets/Game/Scenes', 'Assets/Settings', 'Sources', 'Docs',
                 'AGENTS.md', '.agents/skills', 'README.md', 'README.zh-CN.md', 'game-platforms.json']
    protected.extend(str(path.relative_to(guest)) for path in (guest / 'Assets').rglob('*.meta'))
    profile = json.loads((guest / 'game-profile.json').read_text())
    before = upgrade_copy(host, guest, upgraded, logs, record, protected, historical)
    if before != inventory(guest, protected) or json.loads((guest / 'game-profile.json').read_text()) != profile:
        raise ValueError('Upgrade changed its input')
    copy_cache(upgraded, guest)
    shutil.copyfile(guest / save, upgraded / save)
    manage(guest, ['iap', 'cloud', 'entitlements'])
    reference = None
    for name, project in [('direct', direct), ('managed', guest), ('upgraded', upgraded)]:
        clean_starter = (project / starter).read_bytes()
        if name != 'direct':
            current = json.loads((project / 'game-profile.json').read_text())
            if current['gameId'] != profile['gameId'] or before != inventory(project, protected):
                raise ValueError('Game identity, settings, assets, metadata, source tables or docs changed: ' + name)
            subprocess.run([sys.executable, '-B', 'Sources/ConfigSource/export_configs.py', '--check', '--bindings'],
                           cwd=project, check=True, timeout=120)
            record(name + '-preserved', 'Passed', identityAndSaltEqual=True, protectedFiles=len(before))
            edit(project / starter, anchor, (FIXTURES / 'UpgradeProbe.cs.in').read_text() + '                ' + anchor)
            # Interrupt channel confirmation after fulfillment. Next Boot must drain it once.
            store = next((project / GAME).rglob('DevelopmentStoreInstaller.cs'))
            clean_store = store.read_bytes()
            edit(store, 'var key = Key(intent.attemptId);',
                 'Debug.Log("HCGF dispatched order");\n            var key = Key(intent.attemptId);')
            edit(store, 'public UniTask ConfirmAsync(string tx, CancellationToken ct) => UniTask.CompletedTask;', """
            private static string pendingTransaction;
            public UniTask ConfirmAsync(string tx, CancellationToken ct)
            {
                if (pendingTransaction == null)
                {
                    pendingTransaction = tx;
                    Debug.Log("HCGF confirmation lost");
                    throw new InvalidOperationException("test acknowledgement lost");
                }
                if (pendingTransaction != tx) throw new InvalidOperationException("different transaction");
                Debug.Log("HCGF recovered confirmation");
                return UniTask.CompletedTask;
            }""")
        composition.stage(project)
        xml = unity_case(project, logs, launch, record, name, method)
        if name != 'direct':
            check_confirmation(xml)
        path = logs / (name + '-composition.json')
        composition.check('hybrid', project, xml, path)
        if reference and reference != path.read_bytes():
            raise ValueError('Hybrid composition differs: ' + name)
        reference = path.read_bytes()
        (project / starter).write_bytes(clean_starter)
        if name != 'direct':
            store.write_bytes(clean_store)
    record('hybrid-parity', 'Passed')
    manage(upgraded, ['toast'])
    unity_case(upgraded, logs, launch, record, 'upgraded-offline', method)
    unity_case(upgraded, logs, launch, record, 'upgraded-docs',
               'HCGF.Tests.FrameworkEditModeTests.Documentation_BilingualPairs_SkillFrontmatter_AndRelativeLinks_AreValid',
               mode='EditMode')
