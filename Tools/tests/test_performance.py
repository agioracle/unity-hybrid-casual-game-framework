import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.common.reports import lost_ack_diagnosis
from verification.verify_performance import PRIMARY, analyze, build, metrics


class PerformanceTests(unittest.TestCase):
    def control(self):
        return dict(timingsEnabled=False, bootRecorded=False, writeRecorded=False,
                    allocationsAvailable=True, readyMs=10, gameplayMs=5,
                    peak=50, afterRelease=25, frames=[2]*1000, frameBytes=[0]*1000,
                    mainNs=[100]*1000, windows=[1]*100, commits=[
                        dict(kib=k, backend=b, ms=list(range(1, 101)), edit=[1]*100,
                             nextFrame=[101]*100, bytes=[50]*100)
                        for b in ('memory', 'file') for k in (64, 256)])

    def test_partial_malformed_or_wrong_mode_cannot_pass(self):
        self.assertEqual(95, metrics(self.control(), False)[PRIMARY])
        for invalidate in (lambda d: d['commits'].pop(), lambda d: d['frames'].pop(),
                           lambda d: d['commits'][0]['ms'].pop(), lambda d: d['windows'].pop(),
                           lambda d: d.update(timingsEnabled=True), lambda d: d.update(peak=float('nan')),
                           lambda d: d.update(peak=24), lambda d: d['frameBytes'].__setitem__(0, 2.5),
                           lambda d: d['commits'][1]['bytes'].__setitem__(0, 0),
                           lambda d: d['commits'][1].update(bytes=[0]*100),
                           lambda d: d['commits'][1].update(edit=[10]*100)):
            raw = self.control()
            invalidate(raw)
            with self.assertRaises(ValueError):
                metrics(raw, False)
        raw = self.control()
        raw.update(timingsEnabled=True, bootRecorded=True)
        with self.assertRaises(ValueError):
            metrics(raw, True)
        raw.update(writeRecorded=True)
        self.assertEqual(95, metrics(raw, True)[PRIMARY])

    def test_refuses_existing_destination_before_staging(self):
        with tempfile.TemporaryDirectory() as d:
            path = Path(d)
            with self.assertRaises(FileExistsError):
                build(path, path, 'baseline', path)
            self.assertEqual([], list(path.iterdir()))

    def test_extra_rounds_require_eighty_percent_and_complete_runs(self):
        sample = metrics(self.control(), False)
        builds = {name: dict(bytes=100) for name in ('baseline', 'candidate')}
        runs = {f'{group}-{i}': sample.copy() for group in ('a','b','base','new','off','on') for i in range(6)}
        for i in range(4):
            runs[f'new-{i}'][PRIMARY] = 80
        self.assertIn('Primary improvement not reproduced', analyze(runs, builds, 6)['issues'])
        runs['new-4'][PRIMARY] = 80
        self.assertEqual('Measured', analyze(runs, builds, 6)['status'])
        with self.assertRaises(ValueError):
            analyze(runs, builds)
        del runs['on-2']
        with self.assertRaises(ValueError):
            analyze(runs, builds, 6)

    def test_pairing_noise_overhead_and_unknown_allocations(self):
        sample = metrics(self.control(), False)
        runs = {f'{group}-{i}': sample.copy() for group in ('a', 'b', 'base', 'new', 'off', 'on') for i in range(5)}
        builds = {name: dict(bytes=100) for name in ('baseline', 'candidate')}
        for i in range(4):
            runs[f'new-{i}'][PRIMARY] = 80
        self.assertEqual('Measured', analyze(runs, builds)['status'])
        for i in range(3):
            runs[f'b-{i}'][PRIMARY] = 125
            runs[f'on-{i}']['frameBytes.p95'] = 1
        runs['new-0'][PRIMARY] = 96
        raw = self.control()
        raw.update(allocationsAvailable=False)
        runs['off-1'] = metrics(raw, False)
        result = analyze(runs, builds)
        self.assertEqual('Review', result['status'])
        self.assertIn('Primary control noise above 5%', result['issues'])
        self.assertIn('Primary improvement not reproduced', result['issues'])
        self.assertIn('Allocation data unavailable', result['issues'])
        self.assertNotIn('frameBytes.p95', runs['off-1'])
        runs['off-1'] = sample
        self.assertIn('timing: frameBytes.p95', analyze(runs, builds)['issues'])

    def test_only_complete_anonymous_recovery_matches_the_oracle(self):
        rows = ['HCGF_TIMING v=1 run=' + 'a'*32 + ' count=36 dropped=0 missing=0 hz=1000']
        for i in range(1, 6):
            events = ['Edit Ok', 'Copy Ok', 'Prepare Ok', 'Copy Ok', 'Encode Ok']
            events += ['Write Indeterminate', 'Recover Committed'] if i == 4 else ['Write Committed']
            rows.extend(f'{i} {event} 1' for event in events + ['Notify Ok'])
        rows.append('fault_position=3')
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'EditMode.xml'
            xml = ('<test-run><test-case fullname="HCGF.Tests.FrameworkEditModeTests.Timing_LostAckBlindControl" '
                   'result="Passed"><output>' + '\n'.join(rows) + '</output></test-case></test-run>')
            path.write_text(xml)
            self.assertEqual('4', lost_ack_diagnosis(path)['request'])
            for old, new in [('4 Recover', '3 Recover'), ('4 Write', '4 token Write'), ('missing=0', 'missing=1'),
                             ('dropped=0', 'dropped=1'), ('fault_position=3', 'fault_position=1'),
                             ('Recover Committed', 'Recover NotCommitted'), ('HCGF_TIMING', 'token\nHCGF_TIMING'),
                             ('</output>', '</output><output>token</output>'), ('a'*32, '0'*32),
                             ('3 Notify Ok 1\n4 Edit Ok 1', '4 Edit Ok 1\n3 Notify Ok 1')]:
                path.write_text(xml.replace(old, new))
                with self.assertRaises(ValueError):
                    lost_ack_diagnosis(path)
