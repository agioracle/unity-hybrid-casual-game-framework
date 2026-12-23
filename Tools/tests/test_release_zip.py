from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verification.common.release_zip import archive_test_result, check_initialized, extract_project
from verification.common.unity import ROOT


class ReleaseZipTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name).resolve()
        self.archive = self.base / 'release.zip'

    def test_in_place_creation_retains_docs_and_trims_kits(self):
        # Fast source-CI counterpart of the Unity wizard matrix, including hidden files.
        with zipfile.ZipFile(self.archive, 'w') as out:
            for name in ('AGENTS.md', 'Docs', '.agents/skills', 'README.md', 'README.zh-CN.md', 'Assets',
                         'Packages', 'ProjectSettings', 'Sources', 'Tools', 'LICENSE', '.gitignore'):
                path = ROOT / name
                for item in path.rglob('*') if path.is_dir() else [path]:
                    if item.is_file() and '__pycache__' not in item.parts and item.name != '.DS_Store':
                        out.write(item, 'HCGF-release/' + item.relative_to(ROOT).as_posix())
        for case, modules, kits in [('default', [], []), ('quests', ['quests'], ['LiveOps']),
                                    ('store', ['iap'], []), ('unlock', ['entitlements'], ['Monetization/Entitlements'])]:
            with self.subTest(case=case):
                root = extract_project(self.archive, self.base / case)
                command = [sys.executable, '-B', 'Tools/create_game.py', '--id', 'com.test.release']
                for module in modules:
                    command.extend(['--module', module])
                subprocess.run(command, cwd=root, check=True, stdout=subprocess.DEVNULL)
                self.assertTrue((root / 'Docs/PROJECT_STRUCTURE.md').is_file())
                self.assertTrue((root / '.agents/skills').is_dir())
                result = check_initialized(root, 'json', modules)
                self.assertEqual(kits, result['kits'])
                if not kits:
                    self.assertFalse((root / 'Assets/Template/Modules').exists())
                    (root / 'AGENTS.md').unlink()
                    with self.assertRaisesRegex(ValueError, 'documentation context'):
                        check_initialized(root, 'json', modules)

    def test_reject_unsafe_or_incomplete_archives(self):
        link = zipfile.ZipInfo('root/link')
        link.external_attr = stat.S_IFLNK << 16
        for names in (['root/../escape'], ['root/one', 'other/two'], [link], ['root/README.md'],
                      ['root/Game.cs', 'root/game.cs']):
            with self.subTest(names=names), tempfile.TemporaryDirectory() as temp:
                with zipfile.ZipFile(self.archive, 'w') as out:
                    for name in names:
                        out.writestr(name, 'contents')
                with self.assertRaises(ValueError):
                    extract_project(self.archive, Path(temp) / 'copy')

    def test_matching_method_in_wrong_fixture_cannot_pass_archive_gate(self):
        xml = self.base / 'results.xml'
        name = 'Documentation_BilingualPairs_SkillFrontmatter_AndRelativeLinks_AreValid'
        xml.write_text('<test-run result="Passed" total="1" passed="1" failed="0" skipped="0">'
                       f'<test-case name="{name}" fullname="Unrelated.Fixture.{name}" result="Passed"/></test-run>')
        self.assertEqual('Failed', archive_test_result(xml, 0, 'EditMode')['status'])

    def test_unrelated_green_suite_cannot_pass_archive_gate(self):
        xml = self.base / 'results.xml'
        xml.write_text('<test-run result="Passed" total="1" passed="1">'
                       '<test-case name="Other" fullname="Other.Fixture.Other" result="Passed"/></test-run>')
        for mode in ('EditMode', 'PlayMode'):
            result = archive_test_result(xml, 0, mode)
            self.assertEqual('Failed', result['status'])
            self.assertIn('Missing regression tests', result['reason'])
