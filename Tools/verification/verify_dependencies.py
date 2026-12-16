#!/usr/bin/env python3
"""Fail closed on floating Git packages, manifest/lock drift and fixed Unity/reference asset GUID drift."""
import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET
ROOT = Path(__file__).resolve().parents[2]
BASELINE = ROOT / 'Tools/verification/contracts/dependency-baseline.json'

def inspect(root):
    errors = []
    manifest = json.loads((root / 'Packages/manifest.json').read_text())['dependencies']
    lock = json.loads((root / 'Packages/packages-lock.json').read_text())['dependencies']
    for name, version in manifest.items():
        if name not in lock: errors.append(name + ': missing lock'); continue
        if lock[name]['version'] != version: errors.append(name + ': lock version differs')
        if '.git' in version or version.startswith(('https:', 'ssh:')):
            revision = version.rsplit('#', 1)[-1]
            if not re.fullmatch('[0-9a-f]{40}', revision): errors.append(name + ': Git revision must be a full commit hash')
            if lock[name].get('hash') != revision: errors.append(name + ': resolved Git hash differs')
        elif not version.startswith('file:') and not re.fullmatch(r'\d+\.\d+\.\d+(?:[-+][\w.-]+)?', version): errors.append(name + ': floating version')
    version = (root / 'ProjectSettings/ProjectVersion.txt').read_text().splitlines()[0].split(': ', 1)[1]
    nuget = {x.attrib['id']: x.attrib['version'] for x in ET.parse(root / 'Assets/packages.config').getroot()}
    guids = {}
    for path in ['Assets/Game/Scenes/Boot.unity', 'Assets/Settings/FrameworkSettings_App.asset', 'Assets/Settings/FrameworkSettings_MiniGame.asset', 'Packages/com.hcgf.framework/Runtime/Bootstrap/Preset/FrameworkSettings.cs']:
        guids[path] = re.search(r'^guid: (.+)$', (root / (path + '.meta')).read_text(), re.M).group(1)
    return {'unity': version, 'packages': manifest, 'nuget': nuget, 'guids': guids}, errors

def main():
    current, errors = inspect(ROOT)
    if '--write-candidate' in sys.argv: BASELINE.write_text(json.dumps(current, indent=2) + '\n')
    baseline = json.loads(BASELINE.read_text())
    if current != baseline: errors.append('Candidate dependency/asset identity baseline changed; review intentional migrations before updating.')
    report = {'status': 'Failed' if errors else 'Passed', 'unity': current['unity'], 'packages': len(current['packages']), 'nuget': len(current['nuget']), 'assetGuids': len(current['guids']), 'errors': errors}
    print(json.dumps(report, indent=2)); return int(bool(errors))
if __name__ == '__main__': sys.exit(main())
