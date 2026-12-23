#!/usr/bin/env python3
"""Compile/test fresh physically trimmed Unity projects. No SDK, source Editor, or existing project is modified."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sys
import time
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.common.unity import ROOT, UNITY, run_process, VERSION
from verification.common.reports import control_digest, digest, evidence_root, test_result
from verification.common.workspace import workspace

RUNTIME = ROOT / 'Packages/com.hcgf.framework/Runtime'
RESULT_POLICY = 'Samples/Assets/Game/Core/Contracts/ResultDecision.cs'
CONTROL_INPUTS = (RESULT_POLICY, 'Packages/com.hcgf.framework/Runtime', 'Packages/com.hcgf.framework/Tests',
                  'Assets/Template/Modules', 'Assets/Packages', 'Packages/packages-lock.json',
                  'ProjectSettings/ProjectVersion.txt', 'Tools/tests/compositions', 'Tools/verification/verify_combinations.py')
PROFILES = {
    'LocalConfig': ('Config', 'HCGF.Config.Remote', ('ConfigInstaller', 'ConfigService', 'RemoteConfigAndLocalization')),
    'RemoteConfig': ('Config', 'HCGF.Assets', ('RemoteConfig',)),
    'CustomAssets': ('Assets', 'YooAsset', (
        'AssetServicesInstaller', 'AssetSettings', 'GameObjectPool', 'IAssetService',
        'ISceneService', 'MemoryPressureService', 'PreloadService')),
}


def create_trimmed(profile, destination):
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
    if profile == 'RemoteConfig':
        copy_tree(source / 'Remote', destination / 'Remote')
    (destination / assembly).write_text(json.dumps(spec, indent=2) + '\n')

CASES = {
    'utility-ai': (['Core', 'Bootstrap', 'UtilityAI'], [], []),
    'rewind': (['Core', 'Bootstrap', 'Rewind'], [], []),
    'simulation': (['Core', 'Bootstrap', 'UtilityAI', 'Rewind'], [], []),
    'core': (['Core', 'Bootstrap'], [], []),
    'iaa': (['Core', 'Bootstrap', 'Session', 'Save', 'Platform', 'RemoteConfig'], ['Monetization'], ['SaveFixture', 'IaaTests', 'RunnerTests']),
    'local-config': (['Core', 'Bootstrap', 'CustomAssets', 'LocalConfig'], [], ['LocalConfigTests']),
    'custom-assets': (['Core', 'Bootstrap', 'CustomAssets'], [], ['CustomAssetsTests']),
    'merge': (['Core', 'Bootstrap', 'Session', 'Save'], [], ['SaveFixture', 'MergePair', 'MergeTests']),
    'iap': (['Core', 'Bootstrap', 'Session', 'Save', 'Purchases'], ['Monetization/Entitlements'], ['SaveFixture', 'IapTests']),
    'liveops': (['Core', 'Bootstrap', 'Session', 'Save'], ['LiveOps'], ['SaveFixture', 'LiveOpsTests']),
    'online': (['Core', 'Bootstrap', 'Session', 'Save', 'Network', 'Cloud'], [], ['SaveFixture', 'OnlineTests']),
    'hybrid': (['Core', 'Bootstrap', 'Session', 'Save', 'Platform', 'RemoteConfig', 'Purchases', 'Cloud', 'Network'], ['Monetization', 'Economy'], ['SaveFixture', 'IaaTests', 'IapTests', 'HybridTests', 'IdleTests']),
}
BASE_PACKAGES = {'com.cysharp.unitask': '2.5.10', 'jp.hadashikick.vcontainer': '1.17.0', 'com.unity.test-framework': '1.1.33', 'com.unity.ext.nunit': '1.0.6'}
MODULES = ['imgui', 'jsonserialize', 'ui', 'physics', 'physics2d', 'animation', 'audio', 'assetbundle', 'unitywebrequest', 'imageconversion']
DLL_PACKAGES = ['R3.1.3.1', 'System.Runtime.CompilerServices.Unsafe.6.0.0', 'System.Threading.Channels.8.0.0', 'Microsoft.Bcl.AsyncInterfaces.6.0.0', 'Microsoft.Bcl.TimeProvider.8.0.0', 'System.ComponentModel.Annotations.5.0.0']


def copy_tree(source, target, ignore=None):
    if not source.is_dir() or source.is_symlink() or any(p.is_symlink() for p in source.rglob('*')):
        raise RuntimeError('Missing or linked source: ' + str(source))
    shutil.copytree(source, target, ignore=ignore)


def package_source(name, version):
    candidates = []
    for path in (ROOT / 'Library/PackageCache').glob(name + '@*'):
        if json.loads((path / 'package.json').read_text()).get('version') == version:
            candidates.append(path)
    if len(candidates) != 1:
        raise RuntimeError('Expected one installed package: ' + name + ' ' + version)
    return candidates[0]


def prepare(name, directory, modules, kits, fixtures):
    project = directory / name
    project.mkdir()  # Refuse to reuse or overwrite any prior project.
    (project / 'ProjectSettings').mkdir(); (project / 'Packages').mkdir(); (project / 'Assets/Tests').mkdir(parents=True)
    (project / 'ProjectSettings/ProjectVersion.txt').write_text('m_EditorVersion: ' + VERSION + '\n')
    packages = dict(BASE_PACKAGES)
    needs_r3 = name not in ('core', 'utility-ai', 'rewind', 'simulation')
    if needs_r3: packages['com.cysharp.r3'] = '1.3.1'
    if 'Assets' in modules: packages['com.tuyoogame.yooasset'] = '2.3.18'
    for package, version in packages.items(): copy_tree(package_source(package, version), project / 'Packages' / package)
    manifest = {'dependencies': packages | {'com.unity.modules.' + m: '1.0.0' for m in MODULES}}
    (project / 'Packages/manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
    if needs_r3:
        for package in DLL_PACKAGES: copy_tree(ROOT / 'Assets/Packages' / package, project / 'Assets/Packages' / package)
    for module in modules:
        if module in PROFILES:
            create_trimmed(module, project / 'Assets/HCGF' / PROFILES[module][0])
            continue
        source = ROOT / 'Packages/com.hcgf.framework/Runtime' / module
        copy_tree(source, project / 'Assets/HCGF' / module, shutil.ignore_patterns('Preset', 'Preset.meta') if module == 'Bootstrap' else None)
        if module in ('UtilityAI', 'Rewind'):
            tests = ROOT / 'Packages/com.hcgf.framework/Tests' / module / (module + 'Tests.cs')
            shutil.copy2(tests, project / 'Assets/Tests' / tests.name)
    for kit in kits: copy_tree(ROOT / 'Assets/Template/Modules' / kit, project / 'Assets/Template' / kit)
    shutil.copy2(ROOT / 'Packages/com.hcgf.framework/Tests/Minimal/MinimalBootTests.cs', project / 'Assets/Tests/MinimalBootTests.cs')
    if 'IdleTests' in fixtures:
        # Exercise the sample's actual pure rule in a second genre, without its UI or progression.
        shutil.copy2(ROOT / RESULT_POLICY, project / 'Assets/Tests/ResultDecision.cs')
    for fixture in fixtures: shutil.copy2(ROOT / 'Tools/tests/compositions' / (fixture + '.cs'), project / 'Assets/Tests' / (fixture + '.cs'))
    refs = ['UniTask', 'VContainer', 'UnityEngine.TestRunner', 'UnityEditor.TestRunner']
    for path in (project / 'Assets').rglob('*.asmdef'): refs.append(json.loads(path.read_text())['name'])
    if needs_r3: refs.append('R3.Unity')
    asm = {'name': 'HCGF.Tests.Combinations', 'references': sorted(set(refs)), 'includePlatforms': ['Editor'], 'overrideReferences': True,
           'precompiledReferences': ['nunit.framework.dll'] + (['R3.dll'] if needs_r3 else []), 'autoReferenced': False, 'defineConstraints': ['UNITY_INCLUDE_TESTS']}
    (project / 'Assets/Tests/HCGF.Tests.Combinations.asmdef').write_text(json.dumps(asm, indent=2) + '\n')
    hashes = {str(p.relative_to(project)): hashlib.sha256(p.read_bytes()).hexdigest() for p in (project / 'Assets').rglob('*') if p.is_file()}
    (project / 'composition.json').write_text(json.dumps({'modules': modules, 'kits': kits, 'sources': hashes}, indent=2) + '\n')
    return project


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--case', dest='cases', action='append', choices=CASES, help='Repeat for a subset. Omit for the full matrix.')
    parser.add_argument('--list', action='store_true', help='List compositions without starting Unity.')
    parser.add_argument('--keep-project', action='store_true')
    args = parser.parse_args()
    selected = list(dict.fromkeys(args.cases or CASES))
    if args.list:
        for name in selected:
            modules, kits, _ = CASES[name]
            print(name, ' + '.join(modules + kits), sep=': ')
        return 0
    with workspace(args.keep_project) as directory:
        return run(selected, directory)


def run(selected, directory):
    stamp = str(time.time_ns()); evidence = evidence_root(ROOT) / ('combinations-' + stamp); evidence.mkdir(parents=True)
    results = []
    inputs = control_digest(ROOT, CONTROL_INPUTS)
    try:
        for name in selected:
            modules, kits, fixtures = CASES[name]
            project = prepare(name, directory, modules, kits, fixtures)
            shutil.copy2(project / 'composition.json', evidence / (name + '.json'))
            print('Running physical composition:', name, flush=True)
            output = evidence / (name + '.xml')
            command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), '-runTests', '-testPlatform', 'EditMode',
                       '-testResults', str(output), '-logFile', str(evidence / (name + '.log'))]
            with (evidence / (name + '.stdout.log')).open('w') as stream: code = run_process(command, stream, 300)
            result = test_result(output, code)
            result.update(composition=name, project=str(project), xmlSha256=digest(output))
            results.append(result)
            print(json.dumps(result), flush=True)
    except (Exception, KeyboardInterrupt) as error:
        results.append({'status': 'Failed', 'error': str(error)})
    passed = len(results) == len(selected) and all(r['status'] == 'Passed' for r in results)
    passed = passed and inputs == control_digest(ROOT, CONTROL_INPUTS)
    (evidence / 'report.json').write_text(json.dumps({'status': 'Passed' if passed else 'Failed', 'inputsSha256': inputs,
        'fullMatrix': set(selected) == set(CASES), 'selected': selected, 'checks': results}, indent=2) + '\n')
    print('Evidence:', evidence, flush=True)
    return 0 if passed else 1


if __name__ == '__main__': sys.exit(main())
