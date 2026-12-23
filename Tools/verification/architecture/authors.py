"""Publish a test-only kit in a disposable distribution. Never edit the host catalog or seed."""
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import uuid

from sync_profiles import SHARED
from verification.common.reports import digest
from verification.common.unity import ROOT

SELECTION = ['score', 'wallet']
KITS = Path('Assets/Template/Modules')
CATALOG = Path('Tools/creation/game_modules.json')
ENTRY = Path('Assets/Game/Bootstrap/GameEntry.cs')
INSTALLER = Path('Assets/Game/Bootstrap/SelectionInstaller.cs')
FIXTURES = ROOT / 'Tools/tests/fixtures'


def distribution(project):
    project.mkdir()  # new, empty directory only
    for name in SHARED:
        src = ROOT / name
        if src.is_dir():
            shutil.copytree(src, project / name, ignore=shutil.ignore_patterns('__pycache__'))
        elif src.is_file():
            shutil.copy2(src, project / name)
    catalog = json.loads((project / CATALOG).read_text())
    rows = catalog['modules']
    doc = (ROOT / 'Docs/ARCHITECTURE_TARGET.md').read_text()
    score = json.loads(re.search(r'```json\n(.*?)\n```', doc, re.S)[1])
    if score['id'] != 'score' or score.get('requires') or not score.get('description'):
        raise ValueError('Unexpected score example')
    rows.append(score)
    # Independent implementation: republish the unmodified Economy assembly under an unknown ID.
    # This intentionally bypasses any generator branches keyed to "economy".
    next(m for m in rows if m['id'] == 'economy')['id'] = 'wallet'
    (project / CATALOG).write_text(json.dumps(catalog, indent=2))
    folder = project / KITS / 'Score'
    folder.mkdir()
    script = folder / 'ScoreInstaller.cs'
    shutil.copyfile(FIXTURES / 'ScoreInstaller.cs.in', script)
    asm = folder / 'HCGF.Template.Score.asmdef'
    asm.write_text(json.dumps(dict(name='HCGF.Template.Score', references=['HCGF.Core', 'VContainer'])))
    seed = project / 'Tools/creation/host-seed.json'
    manifest = json.loads(seed.read_text())
    for file in (folder, script, asm):
        meta = Path(str(file) + '.meta')
        guid = uuid.uuid5(uuid.NAMESPACE_URL, 'hcgf-test/' + file.name).hex
        meta.write_text('fileFormatVersion: 2\nguid: ' + guid + '\n' + ('folderAsset: yes\n' if file.is_dir() else ''))
        manifest[meta.relative_to(project).as_posix()] = digest(meta)
        if file.is_file():
            manifest[file.relative_to(project).as_posix()] = digest(file)
    seed.write_text(json.dumps(manifest, sort_keys=True, indent=2))


def preview(project, add, selection=SELECTION):
    create = [sys.executable, '-B', 'Tools/create_game.py', '--id', 'com.test.initialization',
              '--name', 'Isolation Probe', '--config', 'none']
    if add:
        subprocess.run(create, cwd=project, stdout=subprocess.DEVNULL, check=True)
        with (project / ENTRY).open('a') as stream:
            stream.write('\n// Private gameplay customization\n')
        cmd = [sys.executable, '-B', 'Tools/manage_modules.py']
    else:
        cmd = create
    for module in selection:
        cmd.extend(['--add' if add else '--module', module])
    if not add:
        cmd.append('--preview')
    report = json.loads(subprocess.check_output(cmd, cwd=project))
    return cmd, report


def snapshot(project):
    files = [ENTRY, ENTRY.with_suffix('.cs.meta'), 'Assets/Game/Scenes/Boot.unity',
             'Assets/Settings/FrameworkSettings_App.asset', 'Assets/Settings/FrameworkSettings_MiniGame.asset']
    result = [digest(project / p) for p in files]
    if None in result:
        raise ValueError('Incomplete customized game')
    return result


def installed(project, selection=SELECTION):
    profile = json.loads((project / 'game-profile.json').read_text())
    kits = sorted({'score': 'Score', 'wallet': 'Economy'}[key] for key in selection)
    if (sorted(profile['requestedModules']) != selection or profile['configSource'] != 'none'
            or profile['kits'] != kits or {'tables', 'localization'}.intersection(profile['resolvedModules'])):
        raise ValueError('Unexpected author kit selection')
    references = {}
    for assembly in ('Bootstrap/Game.Bootstrap', 'Features/Game.Features', 'Tests/PlayMode/Game.Tests.PlayMode'):
        path = project / 'Assets/Game' / (assembly + '.asmdef')
        refs = json.loads(path.read_text())['references']
        if sorted(r for r in refs if r.startswith('HCGF.Template.')) != ['HCGF.Template.' + kit for kit in kits]:
            raise ValueError('Unexpected kit references in ' + assembly)
        references[assembly] = sorted(refs)
    for path in (project / KITS).rglob('*'):
        if path.is_file() and path.suffix != '.meta' and not Path(str(path) + '.meta').is_file():
            raise ValueError('Missing kit metadata: ' + str(path))
    return dict(plan=profile, installer=(project / INSTALLER).read_text(), references=references,
                guids={str(p.relative_to(project)): re.search(r'^guid: (\w+)', p.read_text(), re.M)[1]
                       for p in (project / KITS).rglob('*.meta')})


def editor_case(directory, logs, launch, suite, record):
    outputs = []
    for add in (False, True):
        case = 'author-add' if add else 'author-create'
        project = directory / case
        distribution(project)
        cmd, expected = preview(project, add)
        before = snapshot(project) if add else None
        rejected = subprocess.run(cmd + ['--add' if add else '--module', 'unpublished'],
                                  cwd=project, capture_output=True, text=True)
        reason = 'Unknown or non-selectable module: unpublished'
        if not rejected.returncode or reason not in rejected.stderr:
            raise ValueError('Unexpected CLI rejection: ' + rejected.stderr)
        (directory / 'selection.json').write_text(json.dumps(dict(config='none', modules=SELECTION)))
        name = 'ManageModulesProbe' if add else 'InitializeProbe'
        method = name + ('.RunAuthors' if add else '.RunArchive')
        probe = project / ('Assets/Editor/' + name + '.cs')
        shutil.copy2(FIXTURES / (name + '.cs.in'), probe)
        from verification.common.workspace import copy_cache
        copy_cache(project)
        code = launch(project, case, ['-executeMethod', method])
        log = (logs / (case + '.log')).read_text(errors='replace')
        if code or ('installation verified' if add else 'initialization verified') not in log:
            raise ValueError('Editor failed: ' + case)
        if 'HCGF_REJECT ' not in log or reason not in log.split('HCGF_REJECT ', 1)[1].split('HCGF_SELECTION ', 1)[0]:
            raise ValueError('Editor and CLI disagree on rejection: ' + case)
        rows = json.loads(re.search(r'HCGF_CATALOG (.+)', log)[1])['modules']
        original = json.loads((project / CATALOG).read_text())['modules']
        for row in original:
            if row['id'] in SELECTION:
                actual = next(m for m in rows if m['id'] == row['id'])
                if any(actual[k] != row[k] for k in ('id', 'title', 'group', 'description')):
                    raise ValueError('Editor catalog mismatch: ' + row['id'])
        keys = 'added' if add else 'resolvedModules'
        ids = re.search(r'HCGF_SELECTION (.+)', log)[1].strip().split(',')
        if sorted(ids) != sorted(expected[keys]) or expected['dependencies']:
            raise ValueError('Editor and CLI disagree on ' + keys)
        if add and snapshot(project) != before:
            raise ValueError('Module addition modified business files')
        outputs.append(installed(project))
        probe.unlink()
        probe.with_suffix('.cs.meta').unlink(missing_ok=True)
        record(case, 'Passed', modules=ids)
        test = project / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
        anchor = '                var shutdown = scope.ShutdownAsync();'
        if test.read_text().count(anchor) != 1:
            raise ValueError('Missing test insertion point')
        test.write_text(test.read_text().replace(anchor, '''                var score = scope.Container.Resolve<HCGF.Template.Score.RunScore>();
                Assert.Zero(score.Value);
                score.Add(7);
                Assert.AreEqual(7, score.Value);
                score.Reset();
                Assert.Zero(score.Value);
                var economy = scope.Container.Resolve<HCGF.Template.Economy.IEconomyService>();
                economy.Grant("test", 2);
                Assert.IsTrue(economy.TrySpend("test", 2));
                Assert.IsFalse(economy.TrySpend("test", 1));
''' + anchor))
        suite(project, case + '-play', 'PlayMode', ['-testFilter', 'StarterPlayTests'])
    if outputs[0] != outputs[1]:
        raise ValueError('New game and offline addition produced different registrations or GUIDs')
    (logs / 'author-equivalence.json').write_text(json.dumps(outputs[0], indent=2))
