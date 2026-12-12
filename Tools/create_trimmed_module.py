#!/usr/bin/env python3
"""Copy one minimal assembly into an empty location in a separate, trimmed project."""
import argparse
import json
from pathlib import Path
import shutil

RUNTIME = Path(__file__).resolve().parents[1] / 'Packages/com.hcgf.framework/Runtime'
PROFILES = {
    'RemoteConfig': ('Config', 'HCGF.Assets', ('RemoteConfig',)),
    'CustomAssets': ('Assets', 'YooAsset', (
        'AssetServicesInstaller', 'AssetSettings', 'GameObjectPool', 'IAssetService',
        'ISceneService', 'MemoryPressureService', 'PreloadService')),
}


def create(profile, destination):
    module, dependency, scripts = PROFILES[profile]
    source = RUNTIME / module
    assembly = f'HCGF.{module}.asmdef'
    spec = json.loads((source / assembly).read_text())
    spec['references'].remove(dependency)
    files = [name + suffix for name in scripts for suffix in ('.cs', '.cs.meta')]
    files.append(assembly + '.meta')
    for name in files + [assembly]:
        if not (source / name).is_file() or (source / name).is_symlink():
            raise ValueError('Missing or linked module source: ' + name)
    destination.mkdir(parents=True, exist_ok=False)
    for file in files:
        shutil.copy2(source / file, destination / file)
    (destination / assembly).write_text(json.dumps(spec, indent=2) + '\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('profile', choices=PROFILES)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    create(args.profile, args.destination)
