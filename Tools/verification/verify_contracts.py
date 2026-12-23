#!/usr/bin/env python3
"""Bind project sources using Unity Roslyn; inspect misuse and candidate API/SPI compatibility. No Unity launch or NuGet downloads."""
import argparse
import hashlib
import json
import re
from pathlib import Path
import shutil
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.architecture.core_inventory import classify
from verification.common.reports import evidence_root
from verification.common.unity import ROOT, UNITY

CONTENTS = UNITY.parents[1]
BASELINE = ROOT / 'Tools/verification/contracts/api-baseline.json'

def candidate_document(previous, current, assemblies):
    if previous.get('status') != 'pre-release candidate':
        raise ValueError('Frozen baseline cannot be overwritten by --write-candidate; use the reviewed version/migration process.')
    retained = {x for x in previous['api'] if x.split('|', 1)[0] not in assemblies and '.Verification.' not in x.split('|', 1)[0]}
    return {'version': 1, 'status': 'pre-release candidate', 'api': sorted(set(current) | retained)}

def compare_api(baseline, current):
    # Private accessors are implementation details, including in older candidate inventories.
    def normalize(line):
        return re.sub(r' (?:private|internal) (?:get|set);', '', line) if '|Property|' in line else line
    baseline = {normalize(x) for x in baseline}
    current = {normalize(x) for x in current}
    removed = []
    for old in sorted(baseline - current):
        parts = old.split('|')
        # A concrete class may implement an additional optional inspection SPI without breaking consumers.
        # Interface inheritance remains strict: it can add obligations to external implementations.
        if len(parts) == 6 and parts[1:3] == ['type', 'Class']:
            old_base, old_interfaces = parts[-1].split(';', 1)
            compatible = False
            for candidate in current:
                new = candidate.split('|')
                if len(new) != 6 or new[:-1] != parts[:-1]: continue
                new_base, new_interfaces = new[-1].split(';', 1)
                if old_base == new_base and set(filter(None, old_interfaces.split(','))) <= set(filter(None, new_interfaces.split(','))):
                    compatible = True; break
            if compatible: continue
        removed.append(old)
    existing_types = {x.split('|')[-2] for x in baseline if '|type|' in x}
    required = sorted(x for x in current - baseline if ('|SPI|' in x or ' abstract ' in x) and any(owner + '.' in x for owner in existing_types))
    return removed, required

def require_platform_assembly(project, selected):
    # A fresh Unity project defaults to the desktop target. Never silently omit the SDK surface.
    for sdk, folder in [('WeChat', 'Assets/WX-WASM-SDK-V2'), ('Douyin', 'Packages/com.bytedance.starksdk')]:
        if not (project / folder).is_dir():
            continue
        name = 'HCGF.Platform.' + sdk
        dll = project / 'Library/ScriptAssemblies' / (name + '.dll')
        if name not in selected or not dll.is_file() or ('HCGF_' + sdk.upper() + '_MINIGAME') not in selected[name].read_text():
            raise ValueError(f'Missing active {name}. Compile the isolated project with -buildTarget WebGL first.')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--project', type=Path, default=ROOT / 'IsolatedProjects/WeChatMiniGame')
    parser.add_argument('--evidence', type=Path, help='New directory for this run only')
    parser.add_argument('--write-candidate', action='store_true', help='Explicitly replace the pre-release baseline after review; never used by CI.')
    args = parser.parse_args()
    evidence = args.evidence.resolve() if args.evidence else evidence_root(ROOT) / ('contracts-' + str(time.time_ns()))
    evidence.mkdir(parents=True)
    project = args.project.resolve()
    roslyn = CONTENTS / 'DotNetSdkRoslyn'
    dotnet = CONTENTS / 'NetCoreRuntime/dotnet'
    runtime = CONTENTS / 'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    try:
        refs = list(runtime.glob('*.dll')) + [roslyn / 'Microsoft.CodeAnalysis.dll', roslyn / 'Microsoft.CodeAnalysis.CSharp.dll']
        exe = evidence / 'ContractCheck.dll'
        compile_args = ['-nologo', '-target:exe', '-out:' + str(exe)] + ['-r:' + str(p) for p in refs] + [str(BASELINE.parent / f) for f in ('ContractCheck.cs', 'CoreInventory.cs')]
        rsp = evidence / 'compiler.rsp'; rsp.write_text('\n'.join('"' + x + '"' for x in compile_args) + '\n')
        subprocess.run([str(dotnet), str(roslyn / 'csc.dll'), '@' + str(rsp)], check=True)
        (evidence / 'ContractCheck.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net6.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': '6.0.21'}}}))
        for name in ['Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll']:
            shutil.copy2(roslyn / name, evidence / name)
        selected = {}
        for p in (project / 'Library/Bee/artifacts').glob('*/*.rsp'):
            name = p.stem
            if not __import__('re').search(r'^-define:.*\bUNITY_EDITOR\b', p.read_text(), __import__('re').M): continue
            if not name.startswith(('HCGF.', 'Game.')) or any(x in name for x in ('.dll.', '.Tests', '.Editor', '.Verification.')): continue
            if name not in selected or p.stat().st_mtime_ns > selected[name].stat().st_mtime_ns: selected[name] = p
        require_platform_assembly(project, selected)
        request = {'project': str(project), 'compilations': [{'name': k, 'rsp': str(v)} for k, v in sorted(selected.items())], 'output': str(evidence / 'semantic.json')}
        fixture_rsp = sorted((project / 'Library/Bee/artifacts').glob('*/HCGF.Tests.rsp'), key=lambda p: p.stat().st_mtime_ns)[-1]
        request['compilations'].append({'name': 'CompatibilityFixtures', 'rsp': str(fixture_rsp), 'sources': [str(ROOT / 'Tools/verification/contracts/fixtures/FixedConsumer.cs')]})
        # Compile the actual first three cookbook blocks in both languages, not a separate hand-maintained copy.
        # Generated games have Game.Features but no sample Game.Tests or mandatory UI kit.
        game_rsp = max((project / 'Library/Bee/artifacts').glob('*/Game.Tests.rsp'),
                       key=lambda p: p.stat().st_mtime_ns, default=None)
        extra = []
        if game_rsp is not None:
            extra.append(str(project / 'Library/ScriptAssemblies/HCGF.Template.UI.dll'))
        else:
            game_rsp = selected.get('Game.Features')
            if game_rsp is None:
                raise ValueError('Compile Game.Features before checking cookbook consumers.')
        for locale in ('md', 'zh-CN.md'):
            text = (ROOT / ('Docs/FEATURE_COOKBOOK.' + locale)).read_text()
            blocks = __import__('re').findall(r'```csharp\n(.*?)```', text, __import__('re').S)[:3]
            if len(blocks) != 3: raise ValueError('Cookbook fixtures missing')
            sources = []
            for number, block in enumerate(blocks):
                path = evidence / ('cookbook-' + locale + '-' + str(number) + '.cs')
                path.write_text(block); sources.append(str(path))
            request['compilations'].append({'name': 'Game.Cookbook.' + locale, 'rsp': str(game_rsp), 'sources': sources, 'extraReferences': extra})
        (evidence / 'request.json').write_text(json.dumps(request))
        completed = subprocess.run([str(dotnet), str(exe), str(evidence / 'request.json')])
        if completed.returncode not in (0, 1): raise ValueError('Semantic analysis could not execute')
        result = json.loads((evidence / 'semantic.json').read_text())
        current = set(result.pop('api'))
        result['coreTypes'] = classify(evidence / 'core-inventory.json', current)
        if result['status'] != 'Passed':
            (evidence / 'report.json').write_text(json.dumps(result, indent=2) + '\n')
            print(json.dumps(result, indent=2)); print('Evidence:', evidence)
            return 1
        assemblies = set(selected)
        previous = json.loads(BASELINE.read_text()) if BASELINE.exists() else {'status': 'pre-release candidate', 'api': []}
        if args.write_candidate:
            BASELINE.write_text(json.dumps(candidate_document(previous, current, assemblies), indent=2) + '\n')
        baseline = {x for x in json.loads(BASELINE.read_text())['api'] if x.split('|', 1)[0] in assemblies}
        removed, new_required = compare_api(baseline, current)
        result.update(status='Failed' if removed or new_required else 'Passed', removed=removed, newRequired=new_required,
            candidateBaseline=hashlib.sha256(BASELINE.read_bytes()).hexdigest(), apiCount=len(current), baselineCount=len(baseline),
            apiSha256=hashlib.sha256('\n'.join(sorted(current)).encode()).hexdigest(), project=str(project), checker=hashlib.sha256((ROOT/'Tools/verification/contracts/ContractCheck.cs').read_bytes()).hexdigest(),
            checkedAssemblies=sorted(assemblies),
            inventoryChecker=hashlib.sha256((ROOT/'Tools/verification/contracts/CoreInventory.cs').read_bytes()).hexdigest(),
            classification=hashlib.sha256((ROOT/'Tools/verification/architecture/core_inventory.py').read_bytes()).hexdigest(),
            runner=hashlib.sha256(Path(__file__).read_bytes()).hexdigest())
        (evidence / 'report.json').write_text(json.dumps(result, indent=2) + '\n')
        print(json.dumps(result, indent=2)); print('Evidence:', evidence)
        return 0 if result['status'] == 'Passed' else 1
    except (OSError, ValueError, IndexError, subprocess.CalledProcessError) as error:
        (evidence / 'report.json').write_text(json.dumps({'status': 'Failed', 'error': str(error)}, indent=2) + '\n')
        print('Contract check failed:', error, '\nEvidence:', evidence, file=sys.stderr)
        return 1
    finally:
        for name in ('ContractCheck.dll', 'Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll'):
            (evidence / name).unlink(missing_ok=True)


if __name__ == '__main__':
    sys.exit(main())
