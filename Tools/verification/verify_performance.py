#!/usr/bin/env python3
"""Compare isolated, headless macOS Development Players. Desktop evidence only."""
import argparse
import hashlib
import json
import math
import platform
import shutil
import sys
import tempfile
import time
from pathlib import Path
from statistics import median

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.common.reports import evidence_root, control_digest, digest
from verification.common.unity import ROOT, UNITY, run_process, VERSION
from verification.common.workspace import copy_cache
from verification.verify_sample import INPUTS, stage

PROBE = ROOT / 'Tools/tests/fixtures/PerformanceProbe.cs.in'
BUILD = ROOT / 'Tools/tests/fixtures/SmokeBuild.cs'


def build(root, logs, name, destination):
    # Stage only into a fresh directory. Never discover a lock after overwriting files.
    destination.mkdir()
    fingerprint = control_digest(root, INPUTS)
    project = stage(root, destination)
    if (project / 'Temp/UnityLockfile').exists() or fingerprint != control_digest(destination, INPUTS):
        raise ValueError('Invalid staged player inputs')
    copy_cache(project)
    editor = project / 'Assets/Editor'
    editor.mkdir(exist_ok=True)
    builder = editor / 'SmokeBuild.cs'
    probe = project / 'Assets/Game/Bootstrap/PerformanceProbe.cs'
    if builder.exists() or probe.exists():
        raise ValueError('Probe would overwrite sample code')
    shutil.copy2(BUILD, builder)
    shutil.copy2(PROBE, probe)
    probe_hash, builder_hash = digest(probe), digest(builder)
    with (logs / (name + '.stdout')).open('w') as output:
        code = run_process([str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project),
                            '-logFile', str(logs / (name + '.log')), '-quit', '-executeMethod', 'SmokeBuild.Run'], output, 600)
    app = project / 'Build/PlayerProbe.app'
    if code or not app.exists() or digest(probe) != probe_hash or digest(builder) != builder_hash:
        raise RuntimeError('Player build failed: ' + name)
    exe, = (app / 'Contents/MacOS').iterdir()
    files = [f for f in sorted(app.rglob('*')) if f.is_file()]
    package = hashlib.sha256()
    for f in files:
        package.update(str(f.relative_to(app)).encode() + digest(f).encode())
    meta = dict(inputs=fingerprint, bytes=sum(f.stat().st_size for f in files), package=package.hexdigest(),
                probe=probe_hash, builder=builder_hash)
    (logs / (name + '.json')).write_text(json.dumps(meta, indent=2))
    return exe


def play(exe, logs, name, trace=False):
    print('Measuring', name, flush=True)
    path = logs / (name + '.json')
    if path.exists():
        raise ValueError('A new run needs fresh evidence')
    with tempfile.TemporaryDirectory() as tmp, (logs / (name + '.stdout')).open('w') as output:
        raw = Path(tmp) / 'measure.json'
        command = ['/usr/bin/env', 'HCGF_PROBE_OUTPUT=' + str(raw), str(exe), '-batchmode', '-nographics',
                   '-logFile', str(logs / (name + '.log'))]
        if trace:
            command.append('-hcgfTimings')
        if run_process(command, output, 180) or not raw.is_file():
            raise RuntimeError('Incomplete player: ' + name)
        shutil.copyfile(raw, path)
    return json.loads(path.read_text())


PRIMARY = '256.file.ms.p95'
PAIRS = 5


def metrics(raw, trace):
    """Keep process-level statistics separate. Never pool frames or commit latencies across runs."""
    if (any(raw.get(k) is not trace for k in ('timingsEnabled', 'bootRecorded', 'writeRecorded'))
            or type(raw['allocationsAvailable']) is not bool):
        raise ValueError('Invalid timing mode or allocation control')
    if len(raw['commits']) != 4 or any(type(r['kib']) is not int for r in raw['commits']) or {
            (row['kib'], row['backend']) for row in raw['commits']} != {
            (k, b) for k in (64, 256) for b in ('memory', 'file')}:
        raise ValueError('Incomplete storage matrix')
    result = {}

    def measure(name, values, count, allocation=False):
        if not isinstance(values, list) or len(values) != count or any(type(v) not in (float, int) or not math.isfinite(v)
                                       or ((allocation or name in ('mainNs', 'peak', 'afterRelease')) and type(v) is not int)
                                       or v < 0 or (not allocation and not v) for v in values):
            raise ValueError('Invalid distribution: ' + name)
        if allocation and not raw['allocationsAvailable']:
            return
        ordered = sorted(values)
        if count == 1:
            result[name] = ordered[0]
        else:
            for p in (50, 95, 99):
                result[f'{name}.p{p}'] = ordered[math.ceil(count * p / 100) - 1]

    for name in ('readyMs', 'gameplayMs', 'peak', 'afterRelease'):
        measure(name, [raw[name]], 1)
    if raw['peak'] < raw['afterRelease']:
        raise ValueError('Inconsistent memory samples')
    for name in ('frames', 'mainNs', 'frameBytes', 'windows'):
        measure(name, raw[name], 100 if name == 'windows' else 1000, name == 'frameBytes')
    for row in raw['commits']:
        for field in ('ms', 'edit', 'nextFrame', 'bytes'):
            measure(f"{row['kib']}.{row['backend']}.{field}", row[field], 100, field == 'bytes')
        if any(not a <= b <= c for a, b, c in zip(row['edit'], row['ms'], row['nextFrame'])):
            raise ValueError('Inconsistent commit timing')
        if raw['allocationsAvailable'] and not all(row['bytes']):
            raise ValueError('Allocation counter failed the save control')
    return result


def compare(pairs):
    if len(pairs) < PAIRS:
        raise ValueError('Incomplete comparison')
    changes = {}
    for field in sorted(set.intersection(*(set(r) for pair in pairs for r in pair))):
        absolute = any(a[field] == 0 for a, _ in pairs)
        delta = [(a[field] - b[field]) * (1 if absolute else 100 / a[field]) for a, b in pairs]
        changes[field] = dict(unit='absolute' if absolute else 'percent', pairs=delta, median=median(delta),
                              improved=sum(v > 0 for v in delta), noise=median(map(abs, delta)))
    return changes


def analyze(runs, builds, count=PAIRS):
    if count < PAIRS or set(runs) != {f'{name}-{i}' for name in ('a','b','base','new','off','on') for i in range(count)}:
        raise ValueError('Incomplete or unexpected launch set')

    def pairs(a, b):
        return [(runs[f'{a}-{i}'], runs[f'{b}-{i}']) for i in range(count)]

    noise = compare(pairs('a', 'b'))
    change = compare(pairs('base', 'new'))
    overhead = compare(pairs('off', 'on'))
    original, current = builds['baseline']['bytes'], builds['candidate']['bytes']
    if any(type(n) is not int or n <= 0 for n in (original, current)):
        raise ValueError('Invalid package size')
    size = dict(baseline=original, candidate=current, improvementPercent=100 * (original - current) / original)
    startup = {}
    for mode, names in [('baseline', ('a', 'b', 'base')), ('candidate', ('new', 'off')), ('enabled', ('on',))]:
        times = [runs[f'{name}-{i}']['readyMs'] for name in names for i in range(count)]
        startup[mode] = dict(count=len(times), median=median(times), minimum=min(times), maximum=max(times))
    issues = []
    for group, values in [('optimization', change), ('timing', overhead)]:
        for field, row in values.items():
            if row['median'] < (0 if row['unit'] == 'absolute' else -5):
                issues.append(f'{group}: {field}')
    if size['improvementPercent'] < -5:
        issues.append('Package grew over 5%')
    if noise[PRIMARY]['noise'] > 5:
        issues.append('Primary control noise above 5%')
    if change[PRIMARY]['median'] < 10 or change[PRIMARY]['improved'] * 5 < count * 4:
        issues.append('Primary improvement not reproduced')
    if not all('frameBytes.p95' in row for row in runs.values()):
        issues.append('Allocation data unavailable')
    return dict(status='Review' if issues else 'Measured', issues=issues, launches=startup, runs=runs,
                control=noise, optimization=change, timing=overhead, package=size)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True, help='Trusted, separate pre-change framework checkout')
    parser.add_argument('--pairs', type=int, default=PAIRS, help='Pairs per comparison, minimum 5')
    args = parser.parse_args()
    baseline = args.baseline.resolve(strict=True)
    if baseline == ROOT or not UNITY.is_file() or platform.system() != 'Darwin':
        parser.error('Requires a separate baseline and the pinned macOS Editor')
    if args.pairs < PAIRS:
        parser.error('At least five pairs are required')
    workload = tuple(p for p in INPUTS if p.startswith('Samples/'))
    if control_digest(baseline, workload) != control_digest(ROOT, workload):
        parser.error('Baseline and candidate need identical Samples content and settings')
    logs = evidence_root(ROOT) / f'performance-{time.time_ns()}'
    logs.mkdir(parents=True)
    print('Evidence:', logs, flush=True)
    protocol = dict(primary=PRIMARY, noiseLimit=5, improvement=10, minimumAgreement=math.ceil(args.pairs * 4 / 5), regressionLimit=5,
                    pairs=args.pairs, unity=VERSION, host=platform.platform(), runner=digest(Path(__file__)),
                    workload='Samples Home, gameplay, 64/256 KiB snapshots, StandaloneOSX Mono Development -nographics')
    (logs / 'protocol.json').write_text(json.dumps(protocol, indent=2))
    report = dict(status='Failed', protocol=protocol, raw={}, builds={})
    try:
        roots = dict(baseline=baseline, candidate=ROOT)
        runs = {}
        with tempfile.TemporaryDirectory(prefix='hcgf-cost-') as temp:
            players = {}
            for key, source in roots.items():
                players[key] = build(source, logs, key, Path(temp).resolve() / key)
                report['builds'][key] = json.loads((logs / (key + '.json')).read_text())
            for left, right in [('a', 'b'), ('base', 'new'), ('off', 'on')]:
                for i in range(args.pairs):
                    for mode in ((right, left) if i % 2 else (left, right)):
                        name = f'{mode}-{i}'
                        player = players['baseline' if mode in ('a', 'b', 'base') else 'candidate']
                        raw = play(player, logs, name, mode == 'on')
                        report['raw'][name] = digest(logs / (name + '.json'))
                        runs[name] = metrics(raw, mode == 'on')
            for key, source in roots.items():
                meta = report['builds'][key]
                if (control_digest(source, INPUTS) != meta['inputs'] or meta['probe'] != digest(PROBE)
                        or meta['builder'] != digest(BUILD) or protocol['runner'] != digest(Path(__file__))):
                    raise ValueError('Benchmark inputs changed during measurement')
        if any(digest(logs / (name + '.json')) != sha for name, sha in report['raw'].items()):
            raise ValueError('Raw measurements changed during comparison')
        report.update(analyze(runs, report['builds'], args.pairs))
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')
    print(report['status'], report['issues'])
    return 0 if report['status'] == 'Measured' else 2


if __name__ == '__main__':
    sys.exit(main())
