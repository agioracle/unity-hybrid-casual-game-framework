#!/usr/bin/env python3
"""Run real UnityWebRequest -> loopback HTTP -> SQLite reference protocol acceptance in SDK-isolated projects."""
import argparse
import json
import os
from pathlib import Path
import selectors
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from common.platform_sdk import TARGETS, preflight
from verification.common.reports import evidence_root
from verification.common.unity import ROOT, UNITY, run_process
from verification.common.workspace import workspace


def main():
    argparse.ArgumentParser(description=__doc__).parse_args()
    with workspace() as directory:
        return run(directory)


def run(directory):
    evidence = evidence_root(ROOT) / ('protocol-' + str(time.time_ns()))
    evidence.mkdir(parents=True)
    results = []
    server = None
    try:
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
            for target in TARGETS:
                project = preflight(ROOT, target)
                report = evidence / (target + '.json')
                os.environ['HCGF_PROTOCOL_REPORT'] = str(report)
                command = [str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget', 'WebGL',
                    '-executeMethod', 'HCGF.Tests.ReferenceProtocolValidation.Run', '-logFile', str(evidence / (target + '.log'))]
                with (evidence / (target + '.stdout.log')).open('w') as output:
                    code = run_process(command, output, 180)
                result = json.loads(report.read_text()) if report.exists() else {'status': 'NotRun'}
                result.update(target=target, exitCode=code)
                if code != 0: result['status'] = 'Failed'
                results.append(result)
                print(json.dumps(result), flush=True)
    except (Exception, KeyboardInterrupt) as error:
        results.append({'status': 'Blocked' if isinstance(error, OSError) else 'Failed', 'error': type(error).__name__})
    finally:
        if server is not None:
            server.terminate()
            try: server.wait(timeout=5)
            except subprocess.TimeoutExpired: server.kill(); server.wait(timeout=5)
            server.stdout.close()
        os.environ.pop('HCGF_PROTOCOL_URL', None); os.environ.pop('HCGF_PROTOCOL_REPORT', None)
        passed = len(results) == len(TARGETS) and all(r['status'] == 'Passed' for r in results)
        (evidence / 'report.json').write_text(json.dumps({'status': 'Passed' if passed else 'Failed', 'checks': results}, indent=2) + '\n')
        print('Evidence:', evidence, flush=True)
    return 0 if passed else 1


if __name__ == '__main__':
    sys.exit(main())
