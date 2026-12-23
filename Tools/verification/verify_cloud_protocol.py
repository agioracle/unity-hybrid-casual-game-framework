#!/usr/bin/env python3
"""Run real UnityWebRequest -> loopback HTTP -> SQLite reference protocol acceptance in disposable desktop or SDK-isolated projects."""
import argparse
import json
import os
from pathlib import Path
import selectors
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common.platform_sdk import Blocked, TARGETS, preflight
from verification.common.reports import evidence_root
from verification.common.unity import ROOT, UNITY, run_process
from verification.common.workspace import workspace


def complete(result, log):
    # Match the reported count with real assertions, including the two lost responses and owner switch.
    required = {'lost import response freezes the original guest', 'guest migration reconciles the committed operation',
                'lost authority response leaves local mirror unchanged', 'second owner has neither grant nor pending order',
                'restart recovers original verified purchase once', 'replayed purchase cannot restore revoked entitlement'}
    prefix = '[Protocol] Passed '
    checks = [line[len(prefix):] for line in log.splitlines() if line.startswith(prefix)]
    return (result.get('transport') == 'UnityWebRequest' and result.get('backend') == 'local SQLite reference'
            and len(set(checks)) == len(checks) == result.get('checks') and len(checks) >= 33 and required <= set(checks))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--desktop', action='store_true', help='Use an isolated Samples copy without mini-game SDKs.')
    args = parser.parse_args()
    with workspace() as directory:
        return run(directory, args.desktop)


def run(directory, desktop=False):
    evidence = evidence_root(ROOT) / ('protocol-' + str(time.time_ns()))
    evidence.mkdir(parents=True)
    targets = ('desktop',) if desktop else TARGETS
    results = []
    server = None
    try:
        if desktop:
            from verification.verify_sample import stage
            from verification.common.workspace import copy_cache
            sample = stage(ROOT, directory)
            copy_cache(sample)
        else:
            for target in TARGETS:
                preflight(ROOT, target)
        with (evidence / 'server-errors.log').open('w') as errors:
            server = subprocess.Popen([sys.executable, str(ROOT / 'Tools/reference_backend/server.py'),
                '--db', str(directory / 'reference.sqlite'), '--port', '0', '--allow-test-login', '--allow-test-faults'], stdout=subprocess.PIPE, stderr=errors, text=True)
            with selectors.DefaultSelector() as selector:
                selector.register(server.stdout, selectors.EVENT_READ)
                if not selector.select(10):
                    raise RuntimeError('Reference server did not become ready')
                ready = json.loads(server.stdout.readline())
            os.environ['HCGF_PROTOCOL_URL'] = 'http://127.0.0.1:' + str(ready['address'][1])
            for target in targets:
                project = sample if desktop else preflight(ROOT, target)
                report = evidence / (target + '.json')
                os.environ['HCGF_PROTOCOL_REPORT'] = str(report)
                command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project),
                    *([] if desktop else ['-buildTarget', 'WebGL']),
                    '-executeMethod', 'HCGF.Tests.ReferenceProtocolValidation.Run', '-logFile', str(evidence / (target + '.log'))]
                with (evidence / (target + '.stdout.log')).open('w') as output:
                    code = run_process(command, output, 180)
                result = json.loads(report.read_text()) if report.exists() else {'status': 'NotRun'}
                result.update(target=target, exitCode=code)
                if code != 0:
                    result['status'] = 'Failed'
                elif result.get('status') == 'Passed' and not complete(
                        result, (evidence / (target + '.log')).read_text(errors='replace')):
                    result.update(status='Failed', reason='Missing or inconsistent protocol assertions')
                results.append(result)
                print(json.dumps(result), flush=True)
    except (Exception, KeyboardInterrupt) as error:
        results.append({'status': 'Blocked' if isinstance(error, (Blocked, OSError)) else 'Failed', 'error': type(error).__name__})
    finally:
        if server is not None:
            server.terminate()
            try: server.wait(timeout=5)
            except subprocess.TimeoutExpired: server.kill(); server.wait(timeout=5)
            server.stdout.close()
        os.environ.pop('HCGF_PROTOCOL_URL', None); os.environ.pop('HCGF_PROTOCOL_REPORT', None)
        passed = len(results) == len(targets) and all(r['status'] == 'Passed' for r in results)
        status = 'Passed' if passed else 'Failed'
        if not passed and results and all(r['status'] == 'Blocked' for r in results):
            status = 'Blocked'
        (evidence / 'report.json').write_text(json.dumps({'status': status, 'checks': results}, indent=2) + '\n')
        print('Evidence:', evidence, flush=True)
    return 0 if passed else 1


if __name__ == '__main__':
    sys.exit(main())
