#!/usr/bin/env python3
"""Generate fresh games and play them. Optionally exercise an IAA to hybrid upgrade in two macOS players."""
import argparse
import json
import shutil
import sys
import time
from create_game import generate, plan
from upgrade_game import upgrade
from verify_minigames import ROOT, UNITY, run_process, test_result

CASES = {
    'cookbook': ('levels', ['wheel']),
    'blank': ('blank', []),
    'levels': ('levels', ['iap']),
    'merge': ('merge', []),
    'runner': ('runner', ['ads']),
    'idle': ('idle', ['ads', 'iap', 'cloud', 'checkin', 'quests']),
    'counter': ('counter', ['iap']),
}
TEMPLATES = ROOT / 'Tools/game_templates'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mac-player', action='store_true')
    parser.add_argument('--case', action='append', choices=CASES)
    args = parser.parse_args()
    stamp = str(time.time_ns())
    directory = ROOT / 'IsolatedProjects' / ('Games-' + stamp)
    logs = ROOT / 'IsolatedProjects/VerificationLogs' / ('starters-' + stamp)
    logs.mkdir(parents=True)
    directory.mkdir(parents=True)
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
        cache = ROOT / 'Library/PackageCache'
        if cache.is_dir():
            shutil.copytree(cache, project / 'Library/PackageCache')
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

    def player_check():
        game_id = 'com.hcgf.upgrade' + stamp
        previous = None
        for version in ['iaa', 'hybrid']:
            if previous:
                project = directory / version
                change = upgrade(previous, project, cloud=True)
                (logs / 'upgrade.json').write_text(json.dumps(change, indent=2))
                for suffix in ('App', 'MiniGame'):
                    path = 'Assets/Settings/FrameworkSettings_' + suffix + '.asset'
                    if (previous / path).read_bytes() != (project / path).read_bytes():
                        raise ValueError('Identity or integrity settings changed.')
                shutil.copytree(previous / 'Library/PackageCache', project / 'Library/PackageCache')
                bootstrap = project / 'Assets/Game/Bootstrap'
                shutil.copy2(TEMPLATES / 'HybridSmoke.cs.in', bootstrap / 'HybridSmoke.cs')
                driver = bootstrap / 'MergePlayerSmoke.cs'
                anchor = 'await UnityEngine.Object.FindObjectOfType<GameLifetimeScope>().ShutdownAsync();'
                driver.write_text(driver.read_text().replace(anchor,
                    'await HybridSmoke.Check(UnityEngine.Object.FindObjectOfType<GameLifetimeScope>());\n                ' + anchor))
            else:
                project = create(version, plan('merge', game_id, ['ads']))
                shutil.copy2(TEMPLATES / 'SmokeBuild.cs', project / 'Assets/Game/Editor')
                shutil.copy2(TEMPLATES / 'MergePlayerSmoke.cs', project / 'Assets/Game/Bootstrap')
            name = version + '-build'
            code = launch(project, name, ['-quit', '-executeMethod', 'SmokeBuild.Run'])
            exe = project / 'Build/Orchard.app/Contents/MacOS' / game_id
            record(name, 'Passed' if code == 0 and exe.is_file() else 'Failed', exitCode=code)
            for phase in (['merge'] if previous is None else ['resume', 'restart']):
                step = version + '-' + phase
                flags = [] if phase == 'merge' else ['-verifyResume']
                if phase == 'restart':
                    flags.append('-verifyOwned')
                code = launch(project, step, flags, exe)
                log = (logs / (step + '.log')).read_text(errors='replace')
                marker = '[PlayerSmoke] ' + ('merge' if phase == 'merge' else 'resume') + ' verified'
                valid = code == 0 and marker in log and 'Exception:' not in log
                if previous:
                    valid = valid and '[PlayerSmoke] entitlement verified' in log
                record(step, 'Passed' if valid else 'Failed', exitCode=code)
            previous = project
    try:
        for case in dict.fromkeys(args.case or CASES):
            name, kits = CASES[case]
            project = create(case, plan(name, 'com.hcgf.' + name + stamp, kits))
            if case == 'cookbook':
                code = launch(project, 'prefab', ['-quit', '-executeMethod', 'CookbookPrefab.Create'])
                record('prefab', 'Passed' if code == 0 else 'Failed', exitCode=code)
            xml = logs / (case + '.xml')
            code = launch(project, case, ['-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'StarterPlayTests', '-testResults', str(xml)])
            record(case, **test_result(xml, code))
        if args.mac_player:
            player_check()
        passed = True
    except (Exception, KeyboardInterrupt) as error:
        results.append({'status': 'Failed', 'error': str(error)})
        print(error, file=sys.stderr)
    finally:
        report = dict(status='Passed' if passed else 'Failed', checks=results, macPlayer=args.mac_player,
                      fullMatrix=set(args.case or CASES) == set(CASES), projects=str(directory))
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')
        print('Evidence:', logs)
    return 0 if passed else 1


if __name__ == '__main__':
    sys.exit(main())
