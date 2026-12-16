import os
import sys
from unittest import mock
import importlib.util
import json
from pathlib import Path
import shutil
import tempfile
import unittest

REPO = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('config_export', REPO / 'Sources/ConfigSource/export_configs.py')
g = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(g)


class ConfigGenerationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        for path in [g.SOURCE, g.GENERATED, g.DATA]:
            shutil.copytree(REPO / path, self.root / path, dirs_exist_ok=True)

        # Run source-switch tests from JSON even when the checkout already uses Excel.
        source = self.root / g.SOURCE
        schema = json.loads((source / 'schema.json').read_text())
        if any('excel' in t for t in [*schema['tables'], schema['localization']]):
            rows, _ = g.luban_input.load(source, schema)
            for table in schema['tables']:
                if table.pop('excel', None):
                    (source / table['file']).write_text(json.dumps({table['member']: rows[table['name']]}))
            schema['localization'].pop('excel', None)
            (source / 'schema.json').write_text(json.dumps(schema))
        if (source / 'Luban').exists():
            (source / 'Luban').rename(source / 'OriginalWorkbooks')

    def snapshot(self):
        return {p.relative_to(self.root).as_posix(): (p.read_bytes(), p.stat().st_mtime_ns)
                for p in self.root.rglob('*') if p.is_file()}

    def test_repeat_generation_is_noop_and_preserves_existing_guids(self):
        before = {p: p.read_bytes() for p in self.root.rglob('*.meta')}
        g.generate(self.root)
        snapshot = self.snapshot()
        self.assertEqual([], g.generate(self.root))
        self.assertEqual(snapshot, self.snapshot())
        self.assertEqual(before, {p: p.read_bytes() for p in before})
        self.assertEqual([], g.generate(self.root, check=True))

    def test_check_detects_hand_edit_and_missing_output_without_writing(self):
        g.generate(self.root)
        file = self.root / g.GENERATED / 'GameConfigTables.cs'
        file.write_text(file.read_text() + '// accidental edit\n')
        (self.root / g.DATA / 'ConfigManifest.asset').unlink()
        snapshot = self.snapshot()
        drift = g.generate(self.root, check=True)
        self.assertIn((g.GENERATED / 'GameConfigTables.cs').as_posix(), drift)
        self.assertIn((g.DATA / 'ConfigManifest.asset').as_posix(), drift)
        self.assertEqual(snapshot, self.snapshot())

    def test_schema_change_updates_dto_and_manifest_from_one_source(self):
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        schema['records'][0]['fields'][2]['default'] = 123
        schema['tables'][0]['location'] = 'Configs/levels_v2'
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        self.assertIn('public int @bossHp = 123;', outputs[g.GENERATED / 'GameConfigTables.cs'])
        self.assertIn('"Configs/levels_v2"', outputs[g.GENERATED / 'ConfigManifest.cs'])

    def test_invalid_source_never_partially_exports(self):
        file = self.root / g.SOURCE / 'shop.json'
        data = json.loads(file.read_text()); data['offers'][0]['costAmount'] = True
        file.write_text(json.dumps(data))
        snapshot = self.snapshot()
        with self.assertRaises(ValueError): g.generate(self.root)
        self.assertEqual(snapshot, self.snapshot())

    def test_duplicate_fields_and_unsupported_types_fail(self):
        file = self.root / g.SOURCE / 'schema.json'
        original = json.loads(file.read_text())
        for change in ('duplicate', 'unsupported', 'escape'):
            schema = json.loads(json.dumps(original))
            if change == 'duplicate': schema['records'][0]['fields'].append(schema['records'][0]['fields'][0])
            if change == 'unsupported': schema['records'][0]['fields'][0]['type'] = 'Dictionary<string, int>'
            if change == 'escape': schema['tables'][0]['file'] = '../levels.json'
            file.write_text(json.dumps(schema))
            with self.assertRaises(ValueError): g.render(self.root)


    def test_mixed_sources_reject_conflicts_missing_tool_and_unsafe_names(self):
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        schema['tables'][0]['excel'] = 'levels.xlsx'
        file.write_text(json.dumps(schema))
        with self.assertRaisesRegex(ValueError, 'Conflicting'):
            g.generate(self.root)
        (file.parent / 'levels.json').rename(file.parent / 'levels.original')
        tools = file.parent / 'Tools/Luban'
        with mock.patch.object(g.luban_input, 'TOOLS', tools):
            (tools / 'ExcelDataReader.dll').write_bytes(b'corrupt')
            with self.assertRaisesRegex(ValueError, 'ExcelDataReader.dll'):
                g.generate(self.root)
            (tools / 'ExcelDataReader.dll').unlink()
            with self.assertRaisesRegex(ValueError, 'ExcelDataReader.dll'):
                g.generate(self.root)
        with self.assertRaises(ValueError):
            g.luban_input.workbook(file.parent, '../escape.xlsx')

    def test_invalid_graph_fails_before_write(self):
        file = self.root / g.SOURCE / 'previews.json'
        original = file.read_text()
        for case in ('duplicate', 'enum', 'reference', 'nested', 'missing', 'overflow'):
            data = json.loads(original)
            row = data['previews'][0]
            if case == 'duplicate': data['previews'].append(row)
            if case == 'enum': row['kind'] = 99
            if case == 'reference': row['level'] = 999
            if case == 'nested': row['items'] = [None]
            if case == 'missing': del row['items'][0]['amount']
            if case == 'overflow': row['items'][0]['amount'] = 2 ** 63
            file.write_text(json.dumps(data))
            snapshot = self.snapshot()
            with self.subTest(case=case), self.assertRaises(ValueError):
                g.generate(self.root)
            self.assertEqual(snapshot, self.snapshot())

    def test_original_scalar_schema_without_index_or_excel(self):
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        schema.pop('enums')
        schema['records'] = schema['records'][:3]
        schema['tables'].pop()
        for table in schema['tables']:
            del table['key']
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        self.assertNotIn('FindByKey', outputs[g.GENERATED / 'GameConfigTables.cs'])

    def test_group_projection_on_nested_json(self):
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        schema['tables'][-1]['server'] = True
        fields = schema['records'][-2]['fields']
        fields[0]['group'] = 'client'
        fields[1]['group'] = 'server'
        file.write_text(json.dumps(schema))
        generated = g.render(self.root)
        client = json.loads(generated[g.DATA / 'Configs/Tables/previews.json'])
        server = json.loads(generated[g.SOURCE / 'Server/previews.json'])
        self.assertEqual({'itemId': 'coin'}, client['previews'][0]['items'][0])
        self.assertEqual({'amount': 50}, server['previews'][0]['items'][0])
        self.assertNotIn(' @amount =', generated[g.GENERATED / 'GameConfigTables.cs'])

    def test_bundled_luban_is_complete(self):
        dll = g.luban_input.bundled_luban()
        self.assertEqual(REPO / g.SOURCE / 'Tools/Luban/Luban.dll', dll)
        deps = json.loads(dll.with_name('Luban.deps.json').read_text())
        for target in deps['targets'].values():
            for package in target.values():
                for path in package.get('runtime', {}):
                    self.assertTrue(dll.with_name(Path(path).name).is_file(), path)

    @unittest.skipUnless(shutil.which(os.environ.get('HCGF_DOTNET', 'dotnet')) and
                         importlib.util.find_spec('openpyxl'), 'Excel requires .NET 10 and openpyxl')
    def test_excel_end_to_end(self):
        import openpyxl
        with mock.patch.object(sys, 'path', [str(REPO / g.SOURCE), *sys.path]):
            import prepare_excel
        file = self.root / g.SOURCE / 'schema.json'
        schema = json.loads(file.read_text())
        expected = g.render(self.root)
        # A delimiter collision must never publish a lossy workbook.
        preview_file = file.parent / 'previews.json'
        original = preview_file.read_text()
        preview_file.write_text(original.replace('"coin"', '"coin,extra"'))
        with self.assertRaises(ValueError):
            prepare_excel.prepare(self.root, ['RewardPreviewTable'])
        self.assertFalse((file.parent / 'Luban/previews.xlsx').exists())
        preview_file.write_text(original)
        prepare_excel.prepare(self.root, [t['name'] for t in schema['tables']] + ['Localization'])
        for name, first, count in [('levels', 1, 5), ('shop', 'coin_pack_small', 3),
                                   ('previews', 'preview_01', 1), ('Localization', 'operation.pending', 91)]:
            sheet = openpyxl.load_workbook(file.parent / 'Luban' / (name + '.xlsx')).active
            self.assertEqual(['##var', '##type', '##group', '##'], [sheet.cell(i, 1).value for i in range(1, 5)])
            self.assertEqual('B5', sheet.freeze_panes)
            self.assertEqual(count + 4, sheet.max_row)
            self.assertEqual(first, sheet['B5'].value)
            self.assertTrue(all(c.value for c in sheet[4][1:]))
        with self.assertRaises(FileExistsError):
            prepare_excel.prepare(self.root, ['LevelConfigTable'])
        for t in schema['tables']:
            src = file.parent / t['file']
            t['excel'] = src.stem + '.xlsx'
            src.rename(src.with_suffix('.original'))
            file.write_text(json.dumps(schema))
            # Exercise mixed ownership after every switch.
            g.render(self.root)
        # With JSON localization, L10n can be a regular business table.
        schema['tables'][-1]['name'] = 'L10n'
        file.write_text(json.dumps(schema))
        self.assertIn(g.DATA / 'Configs/Tables/previews.json', g.render(self.root))
        schema['tables'][-1]['name'] = 'RewardPreviewTable'
        schema['localization']['excel'] = 'Localization.xlsx'
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        for path, text in outputs.items():
            if path.suffix == '.json':
                before = expected.get(path, (self.root / path).read_text())
                self.assertEqual(json.loads(before), json.loads(text), path)
            else:
                self.assertEqual(expected[path], text, path)
        self.assertTrue(g.generate(self.root))
        snapshot = self.snapshot()
        self.assertEqual([], g.generate(self.root, check=True))
        self.assertEqual(snapshot, self.snapshot())
        # Verify edits flow from the workbook, including client/server projections.
        schema['tables'][0]['server'] = True
        schema['records'][0]['fields'][1]['group'] = 'client'
        schema['records'][0]['fields'][-1]['group'] = 'server'
        file.write_text(json.dumps(schema))
        xlsx = file.parent / 'Luban/levels.xlsx'
        book = openpyxl.load_workbook(xlsx)
        book.active['C3'] = 'c'
        book.active['F3'] = 's'
        for address, invalid, message in [('B2', 'long', '##type'), ('B3', 's', '##group'),
                                          ('B4', None, 'description'), ('A2', None, 'header')]:
            original_cell = book.active[address].value
            book.active[address] = invalid
            book.save(xlsx)
            with self.assertRaisesRegex(ValueError, message):
                g.render(self.root)
            book.active[address] = original_cell
        book.active['D5'] = 123
        book.save(xlsx)
        outputs = g.render(self.root)
        row = json.loads(outputs[g.DATA / 'Configs/Tables/levels.json'])['levels'][0]
        self.assertEqual(123, row['bossHp'])
        self.assertNotIn('rewardCoins', row)
        self.assertNotIn('bossNameKey', json.loads(outputs[g.SOURCE / 'Server/levels.json'])['levels'][0])
        self.assertTrue(g.generate(self.root, check=True))
        book.active['C5'] = '="boss.slime"'
        book.save(xlsx)
        with self.assertRaisesRegex(ValueError, 'C5.*literal.*bossNameKey'):
            g.render(self.root)
        book.active['C5'] = '=literal'
        book.active['C5'].data_type = 's'
        book.save(xlsx)
        result = g.render(self.root)
        self.assertEqual('=literal', json.loads(result[g.DATA / 'Configs/Tables/levels.json'])['levels'][0]['bossNameKey'])
        book.active['G1'] = 'unexpected'
        book.save(xlsx)
        with self.assertRaisesRegex(ValueError, 'columns'):
            g.render(self.root)
        book.active.delete_cols(7)
        book.active['D5'] = None
        book.save(xlsx)
        with self.assertRaisesRegex(ValueError, 'bossHp'):
            g.render(self.root)
        book.active['D5'] = 123
        book.active['B5'] = 999
        book.save(xlsx)
        snapshot = self.snapshot()
        with self.assertRaisesRegex(ValueError, 'missing LevelConfigTable'):
            g.generate(self.root)
        self.assertEqual(snapshot, self.snapshot())


if __name__ == '__main__': unittest.main()
