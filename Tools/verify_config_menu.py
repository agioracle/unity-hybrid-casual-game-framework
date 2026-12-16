#!/usr/bin/env python3
"""Exercise actual Editor commands on fresh projects, including a JSON schema reload."""
import json
import os
import shutil
import subprocess
import sys
import time

from create_game import generate, plan, project_plan
from verify_minigames import ROOT, UNITY, run_process


def main():
    os.environ.setdefault('HCGF_PYTHON', sys.executable)
    base = ROOT / 'IsolatedProjects' / ('ConfigMenu-' + str(time.time_ns()))
    base.mkdir(parents=True)
    print(base, flush=True)
    for kind in ('json', 'excel', 'levels', 'none'):
        profile = (plan('levels', 'com.hcgf.probe', []) if kind == 'levels'
                   else project_plan('com.hcgf.probe', config=kind))
        project = generate(base / kind, profile)
        if (ROOT / 'Library/PackageCache').is_dir():
            shutil.copytree(ROOT / 'Library/PackageCache', project / 'Library/PackageCache')
        shutil.copyfile(ROOT / 'Tools/game_templates/ConfigMenuProbe.cs.in',
                        project / 'Assets/Editor/ConfigMenuProbe.cs')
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
        log = base / (kind + '.log')
        if (project / 'Temp/UnityLockfile').exists():
            raise RuntimeError('Editor lock on ' + str(project))
        with log.with_suffix('.stdout').open('w') as out:
            code = run_process([str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project),
                                '-executeMethod', 'ConfigMenuProbe.Run', '-logFile', str(log)], out, 240)
        text = log.read_text()
        if code or 'ConfigMenuProbe passed' not in text:
            raise RuntimeError(str(log))
        if kind != 'none':
            folder = source / ('Luban/Excels' if kind == 'excel' else 'JSON')
            if '[HCGF/Config] Source ' + str(folder) not in text:
                raise RuntimeError('Wrong source folder in ' + str(log))
            subprocess.run([sys.executable, str(source / 'export_configs.py'), '--check'], check=True)
        print(kind, 'passed', flush=True)


if __name__ == '__main__':
    main()
