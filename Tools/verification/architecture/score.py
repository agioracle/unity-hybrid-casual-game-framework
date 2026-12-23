"""Play one synthetic save across enabled, headless, disabled, trimmed and reinstalled builds."""
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

from common.project_files import inventory
from manage_modules import ASSEMBLIES
from sync_profiles import SHARED, check_closed
from verification.architecture import authors
from verification.common.reports import asset_result, digest
from verification.common.workspace import copy_cache

GAME = Path('Assets/Game')
FEATURES = GAME / 'Features'
TESTS = GAME / 'Tests/PlayMode'
SCOPE = GAME / 'Bootstrap/GameLifetimeScope.cs'
LOADER = GAME / 'Bootstrap/LocalAssets.cs'
FIXTURES = authors.FIXTURES / 'score'
ARCHIVE = 'score-test.json'
CONSUMERS = ('Score', 'Merge', 'Idle')
ROOTS = [authors.KITS / 'Score', *(FEATURES / name for name in CONSUMERS)]
WIRING = [Path('game-profile.json'), authors.INSTALLER, *(GAME / (n + '.asmdef') for n in ASSEMBLIES)]
REGISTRATIONS = '''
            builder.Register<Game.Features.Merge.MergeScoring>(Lifetime.Singleton);
            builder.Register<Game.Features.Idle.IdleScoring>(Lifetime.Singleton);'''
PROGRESS = '''
            builder.RegisterSaveable<Game.Features.Score.ScoreProgress>();'''
WINDOW = '''
            builder.RegisterWindow<Game.Features.Score.ScorePresenter>(
                new UIWindowConfig("UI/Score", UILayer.Popup));'''


def replace(source, anchor, value):
    if source.count(anchor) != 1:
        raise ValueError('Missing or ambiguous fixture anchor: ' + anchor)
    return source.replace(anchor, value)


def install(project):
    before = authors.snapshot(project)
    cmd = [sys.executable, '-B', 'Tools/manage_modules.py', '--add', 'score']
    plan = json.loads(subprocess.check_output(cmd, cwd=project))
    if plan['added'] != ['score'] or set(plan['updated']) != set(map(str, WIRING)):
        raise ValueError('Unexpected score installation plan')
    subprocess.run(cmd + ['--apply', plan['token']], cwd=project, stdout=subprocess.DEVNULL, check=True)
    if authors.snapshot(project) != before:
        raise ValueError('Offline install changed user files')
    return authors.installed(project)


def add_features(project):
    for name in CONSUMERS:
        folder = project / FEATURES / name / 'Scripts'
        folder.mkdir(parents=True)
        for source in FIXTURES.glob(name + '*.cs.in'):
            if source.name != 'ScoreProbe.cs.in':
                shutil.copyfile(source, folder / source.stem)
    shutil.copyfile(authors.FIXTURES.parent / 'compositions/MergePair.cs',
                    project / FEATURES / 'Merge/Scripts/MergePair.cs')


def wire(project, scope, loader, screen, progress=True):
    if screen:
        scope = replace(scope, 'StartupView.Create(uiFont), ResolveTable)',
                        'StartupView.Create(uiFont), ResolveTable).WithScore('
                        'Game.Features.Score.ScoreView.Create(transform, uiFont))')
        loader = replace(loader, '        public bool IsLocationValid', '''        public LocalAssets WithScore(GameObject prefab)
        {
            _prefabs.Add("UI/Score", prefab);
            return this;
        }

        public bool IsLocationValid''')
        guard = '            if (IsInitialized && !_disposed && typeof(T) == typeof(TextAsset)'
        loader = replace(loader, guard, '''            if (IsInitialized && !_disposed && location == "UI/Score" &&
                typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var score))
                return UniTask.FromResult(new AssetLease<T>(score as T, Borrowed.Instance));
''' + guard)
    (project / LOADER).write_text(loader)
    registration = REGISTRATIONS + (PROGRESS if progress else '') + (WINDOW if screen else '')
    anchor = 'InstallSelection(builder);'
    (project / SCOPE).write_text(replace(scope, anchor, anchor + registration))


def instrument(project):
    # Reuse the real startup, reload and awaited shutdown checks. Only expose keys in the test adapter.
    tests = project / TESTS
    adapter = tests / 'IsolatedGameTest.cs'
    anchor = '        private readonly Dictionary<string, string> _values'
    adapter.write_text(replace(adapter.read_text(), anchor, '        internal IEnumerable<string> Keys => _values.Keys;\n' + anchor))
    starter = tests / 'StarterPlayTests.cs'
    source = replace(starter.read_text(), 'sealed class StarterPlayTests', 'sealed partial class StarterPlayTests')
    source = replace(source, 'for (int pass', 'RestoreStore();\n            for (int pass')
    source = replace(source, 'var shutdown =', 'yield return CheckScore(scope.Container, pass);\n                var shutdown =')
    starter.write_text(replace(source, 'if (scope) Object.Destroy', 'ExportStore(pass);\n                if (scope) Object.Destroy'))


def entries(xml, expected):
    cases = list(ET.parse(xml).iter('test-case'))
    if (len(cases) != 1 or cases[0].get('result') != 'Passed' or
            cases[0].get('fullname') != 'Game.Tests.PlayMode.StarterPlayTests.BootInteractAndReload'):
        raise ValueError('Expected the generated game boot test')
    rows = re.findall(r'^HCGF_SCORE (\d+) (.+)$', cases[0].findtext('output', ''), re.M)
    if [key for key, _ in rows] != ['0', '1']:
        raise ValueError('Missing score reload evidence')
    records = [json.loads(value) for _, value in rows]
    wanted = dict(moduleId='game.score', saveKey='score.best', schemaVersion=2,
                  resetPolicy=1, syncEligible=False, payload='{"points":%d}' % expected)
    # Compare JSON types too. In Python False == 0 and True == 1.
    if any(json.dumps(row, sort_keys=True) != json.dumps(wanted, sort_keys=True) for row in records):
        raise ValueError('Unexpected score record after reload')
    return records[0]


def files(project):
    # Only the test driver changes between builds. Include both sides of every Unity asset pair,
    # the untouched wallet and startup, wiring, profile, settings and sources outside Features.
    result = inventory(project, ['Assets', 'game-profile.json'])
    for name in list(result):
        if name in (str(TESTS / 'ScoreProbe.cs'), str(TESTS / 'ScoreProbe.cs.meta')):
            del result[name]
        elif name.endswith('.meta'):
            if not (project / name[:-5]).exists():
                raise ValueError('Orphan metadata: ' + name)
        elif name.startswith(('Assets/Game/', 'Assets/Template/')) and name + '.meta' not in result:
            raise ValueError('Missing metadata: ' + name)
    return result


def compare(project, expected):
    actual = files(project)
    changed = sorted(k for k in actual.keys() | expected.keys() if actual.get(k) != expected.get(k))
    if changed:
        raise ValueError('Unexpected project changes: ' + ', '.join(changed[:10]))


def missing_reference(full, logs, launch, record):
    # The two real consumers must fail specifically because their kit reference was dropped.
    asm = full / FEATURES / 'Game.Features.asmdef'
    original = asm.read_bytes()
    spec = json.loads(original)
    spec['references'].remove('HCGF.Template.Score')
    name = 'score-missing-reference'
    try:
        asm.write_text(json.dumps(spec))
        code = launch(full, name, ['-quit'])
    finally:
        asm.write_bytes(original)
    errors = (logs / (name + '.log')).read_text(errors='replace').splitlines()
    matches = score_errors(errors)
    record(name, 'Passed' if code == 1 and matches else 'Failed', compilerExit=code, errors=matches)


def score_errors(lines):
    errors = sorted(set(line.strip() for line in lines if 'error CS' in line))
    consumers = set()
    for line in errors:
        match = re.search(r'Assets/Game/Features/(Merge/Scripts/MergeScoring|Idle/Scripts/IdleScoring|'
                          r'Score/Scripts/ScoreProgress)\.cs\(\d+,\d+\): error (CS\d+): (.*)', line)
        if not match:
            return []
        path, code, reason = match.groups()
        if code == 'CS0234' and "'Score'" in reason and "'HCGF.Template'" in reason:
            consumers.add(path.split('/')[0])
        elif code != 'CS0246' or "'RunScore'" not in reason:
            return []
    return errors if {'Idle', 'Merge'} <= consumers else []


def trim(full, bare, wiring):
    # Start from the played, disabled game. Copy its actual inputs and adapter, never Library.
    check_closed(full)
    bare.mkdir()
    for name in (*SHARED, ARCHIVE):
        src = full / name
        if src.is_dir():
            shutil.copytree(src, bare / name)
        elif src.is_file():
            shutil.copy2(src, bare / name)
    # Move the exact roots and metadata out of Unity. Only the five generator-owned files
    # modified by offline installation revert to their original wallet-only bytes.
    parked = bare.parent / 'parked'
    for root in ROOTS:
        for rel in (root, root.with_suffix('.meta')):
            (parked / rel).parent.mkdir(parents=True, exist_ok=True)
            (bare / rel).rename(parked / rel)
    for rel, data in wiring.items():
        (bare / rel).write_bytes(data)
    return parked


def editor_case(directory, logs, launch, suite, record):
    bare, full = directory / 'score-trimmed-game', directory / 'score-game'
    authors.distribution(full)
    cmd, _ = authors.preview(full, False, ['wallet'])
    subprocess.run(cmd[:-1], cwd=full, stdout=subprocess.DEVNULL, check=True)
    authors.installed(full, ['wallet'])
    instrument(full)
    wallet = files(full)
    wiring = {rel: (full / rel).read_bytes() for rel in WIRING}
    scope, loader = (full / SCOPE).read_text(), (full / LOADER).read_text()
    first = install(full)
    add_features(full)
    copy_cache(full)
    history = []

    def play(project, stage, symbol, before, after):
        name = 'score-' + stage
        code = (FIXTURES / 'ScoreProbe.cs.in').read_text()
        for token, value in (('@BALANCE@', len(history) * 2), ('@BEFORE@', before), ('@AFTER@', after)):
            code = code.replace(token, str(value))
        (project / TESTS / 'ScoreProbe.cs').write_text(('#define ' + symbol + '\n' if symbol else '') + code)
        archive = project / ARCHIVE
        previous = digest(archive)
        if previous != (history[-1]['output'] if history else None):
            raise ValueError('Test storage was not transferred intact')
        suite(project, name, 'PlayMode', ['-testFilter', 'StarterPlayTests.BootInteractAndReload'])
        xml = logs / (name + '.xml')
        entry = entries(xml, after)
        if before == after and entry != history[-1]['entry']:
            raise ValueError('Inactive record changed: ' + name)
        if not archive.is_file() or digest(archive) == previous:
            raise ValueError('Missing wallet writes: ' + name)
        history.append(dict(stage=stage, input=previous, output=digest(archive), entry=entry, xml=digest(xml)))

    wire(full, scope, loader, True)
    play(full, 'enabled', 'SCREEN', 0, 10)
    original = files(full)
    ui = full / FEATURES / 'Score/Scripts/ScoreView.cs'
    for path in (ui, ui.with_suffix('.cs.meta')):
        path.rename(directory / path.name)
    wire(full, scope, loader, False)
    play(full, 'headless', '', 10, 11)
    wire(full, scope, loader, False, progress=False)
    play(full, 'run-only', 'RUN_ONLY', 11, 11)
    (full / SCOPE).write_text(scope)
    play(full, 'disabled', 'DISABLED', 11, 11)

    parked = trim(full, bare, wiring)
    # A deliberate compilation failure can leave UnityLockfile. Never reopen that copy.
    missing_reference(full, logs, launch, record)
    compare(bare, wallet)
    authors.installed(bare, ['wallet'])
    copy_cache(bare)
    play(bare, 'trimmed', 'TRIMMED', 11, 11)
    compare(bare, wallet)
    omitted = [*ROOTS, Path('Library/ScriptAssemblies/HCGF.Template.Score.dll')]
    if any((bare / path).exists() for path in omitted):
        raise ValueError('Score kit survived physical removal')

    if install(bare) != first:
        raise ValueError('Reinstallation changed the plan, installer, references or kit GUIDs')
    for name in CONSUMERS:
        src = parked / FEATURES / name
        shutil.copytree(src, bare / FEATURES / name)
        shutil.copy2(src.with_suffix('.meta'), bare / FEATURES / (name + '.meta'))
    for path in (ui, ui.with_suffix('.cs.meta')):
        shutil.copy2(directory / path.name, bare / path.relative_to(full))
    wire(bare, scope, loader, True)
    play(bare, 'restored', 'SCREEN', 11, 14)
    compare(bare, original)
    evidence = dict(history=history, files={k: v for k, v in original.items() if wallet.get(k) != v},
                    omitted=[str(p) for p in omitted], comparedFiles=dict(trimmed=len(wallet), restored=len(original)),
                    references=first['references'], installer=first['installer'])
    (logs / 'score-lifecycle.json').write_text(json.dumps(evidence, indent=2) + '\n')
    contracts = logs / 'score-contracts'
    subprocess.run([sys.executable, '-B', str(Path(__file__).resolve().parents[1] / 'verify_contracts.py'),
                    '--project', str(bare), '--evidence', str(contracts)], check=True)
    checked = json.loads((contracts / 'report.json').read_text())['checkedAssemblies']
    required = {'Game.Features', 'Game.Bootstrap', 'HCGF.Template.Score', 'HCGF.Template.Economy'}
    record('score-contracts', 'Passed' if required.issubset(checked) else 'Failed', assemblies=checked)
    name = 'score-assets'
    result = launch(bare, name, ['-quit', '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch'])
    record(name, **asset_result(logs / (name + '.log'), result))
