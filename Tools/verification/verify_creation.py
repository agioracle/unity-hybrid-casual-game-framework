#!/usr/bin/env python3
"""Generate fresh games and play them. Optionally exercise an IAA to hybrid upgrade in two macOS players."""
import argparse
import json
import os
import subprocess
import shutil
import sys
import time
import xml.etree.ElementTree as ET
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common.platform_sdk import TARGETS, preflight, sdk_inputs, copy_sdk_input
from sync_profiles import SHARED, sync_all
from creation.generator import export, generate, project_plan
from upgrade_game import upgrade
from verification.architecture import composition
from verification.common.unity import ROOT, UNITY, run_process
from verification.common.reports import evidence_root, test_result, asset_result, digest
from verification.common.release_zip import archive_test_result, check_initialized, extract_project
from verification.common.workspace import workspace, copy_cache
from verification.platforms.minigames import run_tests, run_exports

PROJECTS = {
    'standard': composition.PROFILES['standard'],
    'full': ('json', ['ads', 'iap', 'cloud', 'economy', 'quests', 'checkin', 'toast', 'flying', 'entitlements', 'debug', 'remote']),
    'no-config': composition.PROFILES['no-config'],
    'xlsx': ('excel', ['quests', 'ads']),
    'daily': ('json', ['checkin', 'toast', 'tables']),
    'offline': ('none', ['ads', 'flying']),
    'store': ('json', ['iap', 'localization']),
    'host': ('json', []),
}

ARCHIVE_CASES = tuple(key for key in PROJECTS if key != 'host')
TEMPLATES = ROOT / 'Tools/tests/fixtures'


def generated(args, base, logs):
    isolated = base / 'IsolatedProjects'
    isolated.mkdir(parents=True)
    targets = [args.target] if args.target else list(TARGETS)
    for target in targets:
        original = preflight(args.sdk_root, target)
        platform = 'WeChat' if target == 'wechat' else 'Douyin'
        profile = project_plan('com.hcgf.generated.' + target, ['economy', 'quests'], platform)
        project = generate(isolated / TARGETS[target], profile)
        for rel in [*sdk_inputs(original, target), 'Assets/MiniGameVerification/Editor', 'Library/PackageCache']:
            copy_sdk_input(original, project, rel)
        if args.export:
            exporter = platform + 'BatchExporter.cs'
            shutil.copy2(ROOT / 'Tools/verification/platforms/exporters' / exporter,
                         project / 'Assets/MiniGameVerification/Editor' / exporter)
        preflight(base, target)
        log = logs / (target + '-profile.log')
        command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget', 'WebGL',
                   '-quit', '-executeMethod', 'Game.Editor.ApplyTarget.Switch', '-logFile', str(log)]
        with (logs / (target + '-profile.stdout')).open('w') as stream:
            code = run_process(command, stream, 420)
        output = log.read_text(errors='replace')
        if 'Unable to update following assemblies:' in output:
            raise RuntimeError('SDK assembly update failed: ' + str(log))
        if code or f'Switched profile -> {platform} Mini Game (SDK detected=True)' not in output:
            raise RuntimeError('Profile did not activate SDK: ' + str(log))
        if run_tests(base, [target], ['EditMode', 'PlayMode', 'Assets'], UNITY, logs=logs):
            return 1
    if args.export:
        return run_exports(base, targets, UNITY, logs=logs)
    return 0


def workflow(args, host, logs):
    logs.mkdir()
    host.mkdir()
    report = {'status': 'Failed', 'host': str(host), 'checks': []}

    def run(folder, name, *flags):
        if (folder / 'Temp/UnityLockfile').exists():
            raise RuntimeError('Editor lock: ' + str(folder))
        copy_cache(folder)
        log = logs / (name + '.log')
        command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(folder), *flags, '-logFile', str(log)]
        with (logs / (name + '.stdout')).open('w') as output:
            code = run_process(command, output, 420)
        if code:
            raise RuntimeError('Failed Unity step: ' + name)
        return log

    def record(name, result):
        report['checks'].append(dict(name=name, **result))
        print(name, result['status'], flush=True)
        if result['status'] != 'Passed':
            raise RuntimeError('Invalid report: ' + name)

    def test(folder, name, flags=()):
        xml = logs / (name + '.xml')
        run(folder, name, *flags, '-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'StarterPlayTests',
            '-testResults', str(xml))
        record(name, test_result(xml, 0))
        check = name + '-assets'
        log = run(folder, check, *flags, '-quit', '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch')
        record(check, asset_result(log, 0))

    try:
        for name in SHARED:
            if name in ('game-profile.json', 'game-platforms.json'):
                continue
            path = ROOT / name
            if path.is_dir():
                shutil.copytree(path, host / name, ignore=shutil.ignore_patterns('__pycache__'))
            elif path.is_file():
                shutil.copy2(path, host / name)
        probe = host / 'Assets/Editor/InitializeProbe.cs'
        shutil.copy2(ROOT / 'Tools/tests/fixtures/InitializeProbe.cs.in', probe)
        log = run(host, 'initialize', '-executeMethod', 'InitializeProbe.Run')
        if 'HCGF initialization verified' not in log.read_text(errors='replace'):
            raise RuntimeError('Editor did not complete initialization')
        record('initialize', {'status': 'Passed'})
        probe.unlink()
        probe.with_suffix('.cs.meta').unlink(missing_ok=True)
        test(host, 'reloaded')
        for target in ('WeChat', 'Douyin'):
            sdk = preflight(args.sdk_root, target.lower())
            donor = host / 'IsolatedProjects' / sdk.name
            for part in [*sdk_inputs(sdk, target.lower()), 'ProjectSettings']:
                copy_sdk_input(sdk, donor, part)
        sentinel = host / 'Sources/sync-probe.txt'
        sentinel.write_text('round two')
        added = sync_all(host, ['WeChat', 'Douyin'])
        if not added['succeeded'] or len(added['results']) != 4:
            raise RuntimeError(str(added))
        sentinel.unlink()
        removed = sync_all(host)
        if not all(x.get('removed') == 1 for x in removed['results']):
            raise RuntimeError(str(removed))
        for item in sync_all(host)['results']:
            target = item['target']
            project = host / 'TargetPlatforms' / ('Isolation Probe_' + target)
            if item.get('updated') != 0:
                raise RuntimeError(str(item))
            record(target + '-sync', {'status': 'Passed', 'verified': item['verified'], 'sdk': item['sdk']})
            build = 'WebGL' if target in ('WeChat', 'Douyin') else target
            if build == 'Android' and not (UNITY.parents[3] / 'PlaybackEngines/AndroidPlayer').exists():
                report['androidBuildSupport'] = 'Missing'
                continue
            flags = ('-buildTarget', build)
            log = run(project, target + '-apply', *flags, '-quit', '-executeMethod', 'Game.Editor.PlatformSyncWindow.ApplyOnOpen')
            text = log.read_text(errors='replace')
            if 'Switched profile ->' not in text or (build == 'WebGL' and 'SDK detected=True' not in text):
                raise RuntimeError('Profile activation failed: ' + target)
            test(project, target, flags)
        report['status'] = 'Passed'
        return 0
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')


# Independent expectations for the six A09 controls. Only alter disposable tests.
CONFIG_CONTROLS = {
    'standard': ('json', True, True), 'xlsx': ('excel', True, True),
    'tables-only': ('json', True, False), 'localization-only': ('json', False, True),
    'no-config': ('none', False, False), 'remote-only': ('none', False, False),
}


def config_control(project, case):
    source, tables, localization = CONFIG_CONTROLS[case]
    remote = case == 'remote-only'
    folder = project / 'Sources/ConfigSource'
    if source == 'none':
        if folder.exists() or (project / 'Assets/Game/Data/Configs').exists():
            raise ValueError('Unexpected config sources or tables in ' + case)
    else:
        if (folder / 'JSON').exists() != (source == 'json') or (folder / 'Luban/Excels').exists() != (source == 'excel'):
            raise ValueError('Wrong authoring source: ' + case)
        expected = {'settingsJson': 'Assets/Game/Data/Configs/Tables/settings.json',
                    'locEnJson': 'Assets/Game/Data/Configs/Localization/loc_en.json',
                    'locZhJson': 'Assets/Game/Data/Configs/Localization/loc_zh.json'}
        for flags in ([], [], ['--check']):
            data = json.loads(subprocess.check_output(
                [sys.executable, '-B', 'Sources/ConfigSource/export_configs.py', '--bindings', *flags], cwd=project, timeout=120))
            actual = {item['field']: item['path'] for item in data['bindings']}
            if (data['status'] != 'Passed' or data['changed'] or len(data['bindings']) != len(expected) or
                    actual != expected or not all((project / path).is_file() for path in expected.values())):
                raise ValueError(f'{case}: unstable export or missing bindings: {data}')
    checks = []
    for contract, present in [('IConfigService', tables), ('ILocalizationService', localization), ('IRemoteConfigService', remote)]:
        # none must not need a new static assembly reference to run this negative check.
        checks.append(f'Assert.AreEqual({str(present).lower()}, scope.Container.TryResolve('
                      f'System.Type.GetType("HCGF.Config.{contract}, HCGF.Config", true), out _));')
    key = 'probe' if case == 'standard' else 'startup.ready'
    if tables:
        checks.append(f'Assert.AreEqual("{key}", scope.Container.Resolve<HCGF.Config.IConfigService>()'
                      '.Get<Game.Core.Configs.ProjectSettingsTable>().FindByKey("startup").textKey);')
    if localization:
        checks.append('var languages = scope.Container.Resolve<HCGF.Config.ILocalizationService>();')
        for language, phrase in [('en', 'Framework ready'), ('zh', '框架已就绪')]:
            expected_text = 'Table reload verified' if case == 'standard' else phrase
            checks.append(f'languages.SetLanguage("{language}");')
            checks.append(f'Assert.AreEqual("{language}", languages.CurrentLanguage);')
            checks.append(f'Assert.AreEqual("{expected_text}", languages.Get("{key}"));')
    if remote:
        checks.append('Assert.IsFalse(scope.Container.Resolve<HCGF.Config.IRemoteConfigService>().IsFetched);')
    test = project / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
    anchor = '                var shutdown = scope.ShutdownAsync();'
    text = test.read_text()
    if text.count(anchor) != 1:
        raise ValueError('Missing config probe insertion point')
    test.write_text(text.replace(anchor, ''.join('                ' + line + '\n' for line in checks) + anchor))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mac-player', action='store_true')
    parser.add_argument('--case', action='append', choices=[*PROJECTS, 'onboarding', 'upgrade', 'ads-only', 'hybrid', 'authors', 'score', 'remote-only', 'tables-only', 'localization-only', 'modules', 'config-menu', 'workflow', 'generated', 'ios'])
    parser.add_argument('--sdk-root', type=Path, default=ROOT, help='Parent of SDK donor IsolatedProjects')
    parser.add_argument('--target', choices=TARGETS, help='Limit generated SDK verification to one platform')
    parser.add_argument('--export', action='store_true', help='Verify generated mini-game exports')
    parser.add_argument('--keep-project', action='store_true', help='Retain temporary projects for debugging')
    parser.add_argument('--release-zip', type=Path, help='Run in-place wizard and full suites on a trusted source ZIP')
    parser.add_argument('--guest-zip', type=Path, help='Optional historical same-generator source ZIP for upgrade')
    args = parser.parse_args()
    if args.guest_zip and ('upgrade' not in (args.case or []) or not args.guest_zip.is_file()):
        parser.error('--guest-zip requires --case upgrade and an existing ZIP')
    extra = ('onboarding', 'upgrade')
    if not args.release_zip and set(extra).intersection(args.case or []):
        parser.error('onboarding and upgrade require --release-zip')
    if args.release_zip:
        if args.mac_player or set(args.case or []) - set(ARCHIVE_CASES + extra):
            parser.error('--release-zip supports only ' + ', '.join(ARCHIVE_CASES + extra))
        if not args.release_zip.is_file():
            parser.error('Missing ZIP: ' + str(args.release_zip))
        args.case = args.case or ARCHIVE_CASES
        os.environ.setdefault('HCGF_PYTHON', sys.executable)
    if (args.target or args.export) and 'generated' not in (args.case or []):
        parser.error('--target and --export require --case generated')
    args.sdk_root = args.sdk_root.resolve()
    with workspace(args.keep_project) as directory:
        return run(args, directory)


def run(args, directory):
    stamp = str(time.time_ns())
    logs = evidence_root(ROOT) / ('creation-' + stamp)
    logs.mkdir(parents=True)
    results = []
    passed = False

    def record(name, status, **details):
        check = dict(name=name, status=status, **details)
        print(json.dumps(check), flush=True)
        results.append(check)
        if status != 'Passed':
            raise RuntimeError('Failed step: ' + name)

    def create(name, profile):
        project = generate(directory / name, profile)
        copy_cache(project)
        return project

    def launch(project, name, options, exe=UNITY):
        if (project / 'Temp/UnityLockfile').exists():
            raise RuntimeError('Editor lock on generated project: ' + str(project))
        command = [str(exe), '-batchmode', '-nographics']
        if exe == UNITY:
            command.extend(['-projectPath', str(project)])
        command.extend([*options, '-logFile', str(logs / (name + '.log'))])
        with (logs / (name + '.stdout')).open('w') as stream:
            return run_process(command, stream, 420 if exe == UNITY else 60)

    archive = None
    cache_source = None
    if args.release_zip:
        archive = directory / 'source.zip'
        shutil.copyfile(args.release_zip, archive)

    def initialize_archive(case, config, modules):
        nonlocal cache_source
        selected = archive
        if case == 'guest' and args.guest_zip:
            selected = directory / 'guest.zip'
            shutil.copyfile(args.guest_zip, selected)
            if digest(selected) == digest(archive):
                raise ValueError('--guest-zip must differ from the candidate. Omit it for a same-source control.')
            record('guest-source', 'Passed', archiveSha256=digest(selected))
        project = extract_project(selected, directory / case)
        # Restore packages from the archive lock once. Never use the authoring checkout's cache.
        if cache_source and selected == archive:
            copy_cache(project, cache_source)
        (project.parent / 'selection.json').write_text(json.dumps(dict(config=config, modules=modules)))
        probe = project / 'Assets/Editor/InitializeProbe.cs'
        shutil.copy2(TEMPLATES / 'InitializeProbe.cs.in', probe)
        step = case + '-initialize'
        code = launch(project, step, ['-executeMethod', 'InitializeProbe.RunArchive'])
        if code or 'HCGF initialization verified' not in (logs / (step + '.log')).read_text(errors='replace'):
            raise RuntimeError('Wizard failed: ' + step)
        probe.unlink()
        probe.with_suffix('.cs.meta').unlink(missing_ok=True)
        record(step, 'Passed', **check_initialized(project, config, modules))
        if not cache_source and selected == archive:
            cache_source = project
        return project

    def suite(project, step, mode, options=()):
        xml = logs / (step + '.xml')
        code = launch(project, step, ['-runTests', '-testPlatform', mode, *options, '-testResults', str(xml)])
        result = archive_test_result(xml, code, mode) if archive else test_result(xml, code)
        if not archive and mode == 'PlayMode' and result['status'] == 'Passed':
            required = ['Game.Tests.PlayMode.StarterPlayTests.BootInteractAndReload']
            if step in composition.PROFILES or step in ('full', 'modules'):
                required.append('Game.Tests.PlayMode.StarterPlayTestsMemory.TrimKeepsActiveObjectsAndReleasesCaches')
            passed = [case.get('fullname') for case in ET.parse(xml).iter('test-case') if case.get('result') == 'Passed']
            invalid = [name for name in required if passed.count(name) != 1]
            if invalid or len(passed) != result['total']:
                result.update(status='Failed', reason='Inconsistent starter probes: ' + str(invalid))
        record(step, **result)

    def config_menu():
        os.environ.setdefault('HCGF_PYTHON', sys.executable)
        for kind in ('json', 'excel', 'none'):
            profile = project_plan('com.hcgf.probe', config=kind)
            step = 'config-menu-' + kind
            project = create(step, profile)
            shutil.copyfile(TEMPLATES / 'ConfigMenuProbe.cs.in', project / 'Assets/Editor/ConfigMenuProbe.cs')
            source = project / 'Sources/ConfigSource'
            if kind != 'none':
                table = next((project / 'Assets/Game/Data/Configs/Tables').glob('*.json'))
                (project / 'probe-table.txt').write_text(str(table))
                table.write_text('[]')
            if kind == 'json':
                schema = source / 'JSON/schema.json'
                data = json.loads(schema.read_text())
                data['tables'].append(dict(data['tables'][0], name='OtherTable', constant='OtherLocation',
                                           location='Configs/other', manifestField='other', file='other.json'))
                shutil.copy2(source / 'JSON/settings.json', source / 'JSON/other.json')
                schema.write_text(json.dumps(data))
            log = logs / (step + '.log')
            code = launch(project, step, ['-executeMethod', 'ConfigMenuProbe.Run'])
            text = log.read_text()
            if code or 'ConfigMenuProbe passed' not in text:
                raise RuntimeError(str(log))
            if kind != 'none':
                folder = source / ('Luban/Excels' if kind == 'excel' else 'JSON')
                if '[HCGF/Config] Source ' + str(folder) not in text:
                    raise RuntimeError('Wrong source folder in ' + str(log))
                subprocess.run([sys.executable, str(source / 'export_configs.py'), '--check'], check=True)
            record(step, 'Passed')

    def player_check():
        game_id = 'com.hcgf.modules' + stamp
        previous = None
        for version in ['iaa', 'hybrid']:
            if previous:
                project = directory / 'player-hybrid'
                change = upgrade(previous, project, cloud=True)
                (logs / 'upgrade.json').write_text(json.dumps(change, indent=2))
                for suffix in ('App', 'MiniGame'):
                    path = 'Assets/Settings/FrameworkSettings_' + suffix + '.asset'
                    if (previous / path).read_bytes() != (project / path).read_bytes():
                        raise ValueError('Identity or integrity settings changed.')
                shutil.copytree(previous / 'Library/PackageCache', project / 'Library/PackageCache')
                bootstrap = project / 'Assets/Game/Bootstrap'
                shutil.copy2(TEMPLATES / 'HybridSmoke.cs.in', bootstrap / 'HybridSmoke.cs')
                driver = bootstrap / 'ModulePlayerSmoke.cs'
                anchor = 'await UnityEngine.Object.FindObjectOfType<GameLifetimeScope>().ShutdownAsync();'
                driver.write_text(driver.read_text().replace(anchor,
                    'await HybridSmoke.Check(UnityEngine.Object.FindObjectOfType<GameLifetimeScope>());\n                ' + anchor))
            else:
                selection = project_plan(game_id, ['economy', 'ads'])
                project = create(version, selection)
                shutil.copy2(TEMPLATES / 'SmokeBuild.cs', project / 'Assets/Editor')
                shutil.copy2(TEMPLATES / 'ModulePlayerSmoke.cs', project / 'Assets/Game/Bootstrap')
            name = version + '-build'
            code = launch(project, name, ['-quit', '-executeMethod', 'SmokeBuild.Run'])
            exe = project / 'Build/PlayerProbe.app/Contents/MacOS' / game_id
            record(name, 'Passed' if code == 0 and exe.is_file() else 'Failed', exitCode=code)
            for phase in (['guest'] if previous is None else ['resume', 'restart']):
                step = version + '-' + phase
                flags = [] if phase == 'guest' else ['-verifyResume']
                if phase == 'restart':
                    flags.append('-verifyOwned')
                code = launch(project, step, flags, exe)
                log = (logs / (step + '.log')).read_text(errors='replace')
                marker = '[PlayerSmoke] ' + ('guest' if phase == 'guest' else 'resume') + ' verified'
                valid = code == 0 and marker in log and 'Exception:' not in log
                if previous:
                    valid = valid and '[PlayerSmoke] entitlement verified' in log
                record(step, 'Passed' if valid else 'Failed', exitCode=code)
            previous = project

    try:
        for case in dict.fromkeys(args.case or PROJECTS):
            if case in ('onboarding', 'upgrade'):
                from verification.architecture import onboarding
                if case == 'onboarding':
                    onboarding.walkthrough(initialize_archive, logs, launch, record)
                else:
                    host = extract_project(archive, directory / 'upgrade-host')
                    onboarding.upgrade_paths(host, initialize_archive, logs, launch, record, bool(args.guest_zip))
                continue
            if case == 'score':
                from verification.architecture.score import editor_case
                editor_case(directory, logs, launch, suite, record)
                continue
            if case == 'authors':
                from verification.architecture.authors import editor_case
                editor_case(directory, logs, launch, suite, record)
                continue
            if case == 'workflow':
                workflow(args, directory / case, logs / case)
                record(case, 'Passed')
                continue
            if case == 'generated':
                code = generated(args, directory / case, logs)
                record(case, 'Failed' if code else 'Passed')
                continue
            if case == 'ios':
                from verification.platforms.ios import check
                (directory / case).mkdir()
                check(directory / case, sample=False)
                record(case, 'Passed')
                continue
            if case == 'config-menu':
                config_menu()
                continue
            if case in composition.PROFILES:
                config, modules = composition.PROFILES[case]
            elif case in ('tables-only', 'localization-only'):
                config, modules = 'json', [case.split('-')[0]]
            elif case == 'remote-only':
                config, modules = 'none', ['remote']
            elif case not in ('host', 'modules'):
                config, modules = PROJECTS[case]
            if archive:
                project = initialize_archive(case, config, modules)
            elif case in ('host', 'modules'):
                project = directory / case
                project.mkdir()
                for filename in ('.gitignore', 'LICENSE', 'AGENTS.md', 'README.md', 'README.zh-CN.md'):
                    shutil.copy2(ROOT / filename, project / filename)
                # Preserve repository context so Unity checks docs and skill links, not only package READMEs.
                for folder in ('Assets', 'Packages', 'ProjectSettings', 'Tools', 'Sources',
                               'Docs', '.agents/skills', '.github/workflows'):
                    shutil.copytree(ROOT / folder, project / folder, ignore=shutil.ignore_patterns('__pycache__'))
                # Samples uses two local UPM paths. Stage only its source folders here.
                from verification.verify_sample import INPUTS
                for folder in INPUTS:
                    if folder.startswith('Samples/'):
                        shutil.copytree(ROOT / folder, project / folder)
                for filename in ('README.md', 'README.zh-CN.md'):
                    shutil.copy2(ROOT / 'Samples' / filename, project / 'Samples' / filename)
                copy_cache(project)
                if case == 'modules':
                    subprocess.run([sys.executable, 'Tools/create_game.py', '--id', 'com.test.modules',
                                    '--module', 'checkin', '--module', 'tables'], cwd=project, check=True)
                    probe = project / 'Assets/Editor/ManageModulesProbe.cs'
                    shutil.copy2(TEMPLATES / 'ManageModulesProbe.cs.in', probe)
                    step = 'modules-apply'
                    code = launch(project, step, ['-executeMethod', 'ManageModulesProbe.Run'])
                    log = (logs / (step + '.log')).read_text(errors='replace')
                    record(step, 'Passed' if not code and 'HCGF module installation verified' in log else 'Failed')
                    probe.unlink()
                    probe.with_suffix('.cs.meta').unlink(missing_ok=True)
            else:
                platform = 'Shared' if case in composition.PROFILES else 'Android'
                project = create(case, project_plan('com.hcgf.' + config + stamp, modules, platform, config))
            if not archive and case in composition.PROFILES:
                composition.stage(project)
            if not archive and (case in composition.PROFILES or case in ('full', 'modules')):
                tests = project / 'Assets/Game/Tests/PlayMode'
                refs = json.loads((tests / 'Game.Tests.PlayMode.asmdef').read_text())['references']
                missing = {'HCGF.Assets', 'HCGF.Audio', 'HCGF.Platform'} - set(refs)
                if missing:
                    raise ValueError('Probe references missing: ' + str(sorted(missing)))
                shutil.copy2(TEMPLATES / 'MemoryProbe.cs.in', tests / 'MemoryProbe.cs')
            if not archive and case == 'store':
                # Only the disposable simulated store is allowed to create test orders.
                test = project / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
                probe = (TEMPLATES / 'CreditProbe.cs.in').read_text()
                anchor = '                var shutdown = scope.ShutdownAsync();'
                if test.read_text().count(anchor) != 1:
                    raise RuntimeError('Missing purchase test insertion point')
                test.write_text(test.read_text().replace(anchor, probe + anchor))
            if not archive and case == 'standard':
                # Change a table value and translations in the generated project, then prove Boot reads them.
                folder = project / 'Sources/ConfigSource/JSON'
                (folder / 'settings.json').write_text(json.dumps({'settings': [{'id': 'startup', 'textKey': 'probe'}]}))
                for source in (folder / 'Localization').glob('*.json'):
                    source.write_text(json.dumps({'entries': [{'key': 'probe', 'value': 'Table reload verified'}]}))
                export(project, 'json')
                test = project / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
                test.write_text(test.read_text().replace('Contains(Application.productName)', 'Contains("Table reload verified")'))
            if not archive and case in CONFIG_CONTROLS:
                config_control(project, case)
            if not archive and case in ('standard', 'xlsx'):
                tests = project / 'Assets/Editor/Tests'
                tests.mkdir()
                shutil.copy2(ROOT / 'Assets/Editor/Creation/Tests/HCGF.Project.Editor.Tests.asmdef', tests)
                shutil.copy2(TEMPLATES / 'ManifestBindingTests.cs.in', tests / 'ManifestBindingTests.cs')
            if case != 'host':
                suite(project, case, 'PlayMode', [] if archive else ['-testFilter', 'StarterPlayTests'])
            if not archive and case in composition.PROFILES:
                composition.check(case, project, logs / (case + '.xml'), logs / (case + '-providers.json'))
            step = case + '-assets'
            code = launch(project, step, ['-quit', '-executeMethod', 'HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch'])
            log = logs / (step + '.log')
            if ('[HCGF Validator] Camera-only host.' in log.read_text(errors='replace')) != (case == 'host'):
                raise RuntimeError('Wrong asset validation scope: ' + case)
            record(step, **asset_result(log, code))
            suite(project, case + '-edit', 'EditMode')
            if case == 'full' and sys.platform == 'darwin':
                # A compiled guard must actually interrupt a non-development player build.
                probe = (TEMPLATES / 'SmokeBuild.cs').read_text().replace('BuildOptions.Development', 'BuildOptions.None')
                (project / 'Assets/Editor/SmokeBuild.cs').write_text(probe)
                step = 'reject-simulated-release'
                code = launch(project, step, ['-quit', '-executeMethod', 'SmokeBuild.Run'])
                log = (logs / (step + '.log')).read_text(errors='replace')
                blocked = code != 0 and 'Replace development adapters in game-profile.json' in log
                record(step, 'Passed' if blocked and not (project / 'Build/PlayerProbe.app').exists() else 'Failed',
                       buildExitCode=code)
        if args.mac_player:
            player_check()
        passed = True
    except (Exception, KeyboardInterrupt) as error:
        results.append({'status': 'Failed', 'error': str(error)})
        print(error, file=sys.stderr)
    finally:
        report = dict(status='Passed' if passed else 'Failed', checks=results, macPlayer=args.mac_player,
                      fullMatrix=set(args.case or PROJECTS) == set(ARCHIVE_CASES if archive else PROJECTS),
                      archiveSha256=digest(archive) if archive else None, projects=str(directory) if args.keep_project else None)
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')
        print('Evidence:', logs)
    return 0 if passed else 1


if __name__ == '__main__':
    sys.exit(main())
