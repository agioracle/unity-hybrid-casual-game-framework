import hashlib
import os
import re
import xml.etree.ElementTree as ET


def evidence_root(root):
    # A persistent runner can contain reports from other commits and failed attempts.
    base = root / 'IsolatedProjects/VerificationLogs'
    run = os.environ.get('HCGF_VERIFY_RUN')
    if not run:
        return base
    if not re.fullmatch(r'[0-9]+-[0-9]+', run):
        raise ValueError('Expected HCGF_VERIFY_RUN to contain run ID and attempt')
    return base / run


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None


def snapshot_timings(result):
    """Attach measured Editor timings without turning machine-dependent numbers into a release gate."""
    rows = []
    for output in result.findall('.//test-case/output'):
        for match in re.finditer(
            r'^snapshot_kib=(\d+) backend=(memory|file) samples=(\d+) '
            r'p50_ms=([\d.]+) p95_ms=([\d.]+) p99_ms=([\d.]+) median_bytes=(unavailable|\d+)\s*$',
            output.text or '', re.MULTILINE
        ):
            kib, backend, samples, median, p95, p99, allocated = match.groups()
            rows.append({'kib': int(kib), 'backend': backend, 'samples': int(samples),
                         'p50Ms': float(median), 'p95Ms': float(p95), 'p99Ms': float(p99),
                         'medianAllocatedBytes': None if allocated == 'unavailable' else int(allocated)})
    return rows


def test_result(path, exit_code, *, sdk=None):
    if not path.is_file():
        return {'status': 'NotRun', 'reason': 'Unity produced no result XML', 'exitCode': exit_code}
    try:
        result = ET.parse(path).getroot()
        total = int(result.attrib.get('total', '0'))
        passed = int(result.attrib.get('passed', '0'))
        failed = int(result.attrib.get('failed', '0'))
        skipped = int(result.attrib.get('skipped', '0'))
        valid = exit_code == 0 and result.tag == 'test-run' and result.attrib.get('result') == 'Passed' and total > 0 and failed == 0 and passed == total and skipped == 0
        check = {'status': 'Passed' if valid else 'Failed', 'total': total, 'passed': passed, 'failed': failed, 'skipped': skipped, 'exitCode': exit_code}
        if valid and sdk:
            fixture = {'wechat': 'WeChatSdkEditModeTests', 'douyin': 'DouyinSdkEditModeTests'}[sdk]
            if not any(fixture in case.get('fullname', '').split('.') for case in result.iter('test-case')):
                check.update(status='Failed', reason='Missing active SDK tests: ' + fixture)
        timings = snapshot_timings(result)
        if timings:
            check['snapshotTimings'] = timings
        return check
    except (ValueError, ET.ParseError) as error:
        return {'status': 'Failed', 'reason': f'Invalid test XML: {error}', 'exitCode': exit_code}


def asset_result(path, exit_code):
    log = path.read_text(errors='replace') if path.is_file() else ''
    reports = re.findall(r'\[HCGF Validator\] Scan Report \((\d+) error\(s\), (\d+) warning\(s\)\)', log)
    if reports:
        errors, warnings = map(int, reports[-1])
        return {'status': 'Passed' if exit_code == 0 and errors == 0 else 'Failed',
                'errors': errors, 'warnings': warnings, 'exitCode': exit_code}
    if exit_code == 0 and '[HCGF Validator] All asset, save-salt, monetization, IL2CPP DI, and DI-boundary checks passed! 0 issues found.' in log:
        return {'status': 'Passed', 'errors': 0, 'warnings': 0, 'exitCode': exit_code}
    return {'status': 'NotRun', 'reason': 'No completed validator report', 'exitCode': exit_code}


def export_result(output, log_path, target, exit_code, started):
    log = log_path.read_text(errors='replace') if log_path.is_file() else ''
    marker = ('[HCGF.Export] WeChat DoExport finished with result: SUCCEED' if target == 'wechat'
              else '[HCGF.Export] Douyin BuildManager.Build finished ->')
    if exit_code != 0 or marker not in log:
        return {'status': 'Failed', 'reason': 'Exporter did not report success', 'exitCode': exit_code}
    wasm = list((output / 'wasmcode').glob('*.wasm*'))
    data = list((output / 'data-package').glob('*.bin*'))
    required = [output / 'game.js', output / 'game.json', *wasm, *data]
    if not wasm or not data or any(not p.is_file() for p in required):
        return {'status': 'Failed', 'reason': 'Required build artifacts missing', 'exitCode': exit_code}
    if any(p.stat().st_mtime < started for p in [*wasm, *data]):
        return {'status': 'Failed', 'reason': 'Stale WASM/data artifacts; cannot attribute to this export', 'exitCode': exit_code}
    return {'status': 'Passed', 'exitCode': exit_code, 'output': str(output),
            'artifacts': {p.relative_to(output).as_posix(): {'sha256': digest(p), 'bytes': p.stat().st_size} for p in required}}
