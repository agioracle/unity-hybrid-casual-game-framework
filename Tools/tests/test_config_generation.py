import os
import sys
from unittest import mock
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess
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
            sample = REPO / 'Samples'
            if path == g.SOURCE:
                shutil.copytree(REPO / path, self.root / path, ignore=shutil.ignore_patterns('JSON', 'registration.enabled'))
            shutil.copytree(sample / path, self.root / path, dirs_exist_ok=True)

        # Run source-switch tests from JSON even when the checkout already uses Excel.
        source = self.root / g.SOURCE
        if g.inputs(source)[0] == 'excel':
            with mock.patch.object(sys, 'path', [str(REPO / g.SOURCE), *sys.path]):
                import prepare_excel
            prepare_excel.switch(self.root, 'json')

    def snapshot(self):
        return {p.relative_to(self.root).as_posix(): (p.read_bytes(), p.stat().st_mtime_ns)
                for p in self.root.rglob('*') if p.is_file()}

    def test_json_export_without_any_excel_files_or_packages(self):
        source = self.root / g.SOURCE
        source.rename(self.root / 'unused')
        source.mkdir()
        shutil.copyfile(self.root / 'unused/export_configs.py', source / 'export_configs.py')
        shutil.copytree(self.root / 'unused/JSON', source / 'JSON')
        for flags in ([], ['--check']):
            result = subprocess.run([sys.executable, '-IS', str(source / 'export_configs.py'), *flags],
                                    cwd=self.root, capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)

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
        file = self.root / g.SOURCE / 'JSON/schema.json'
        schema = json.loads(file.read_text())
        schema['records'][0]['fields'][2]['default'] = 123
        schema['tables'][0]['location'] = 'Configs/levels_v2'
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        self.assertIn('public int @bossHp = 123;', outputs[g.GENERATED / 'GameConfigTables.cs'])
        self.assertIn('"Configs/levels_v2"', outputs[g.GENERATED / 'ConfigManifest.cs'])

    def test_invalid_source_never_partially_exports(self):
        file = self.root / g.SOURCE / 'JSON/shop.json'
        data = json.loads(file.read_text()); data['offers'][0]['costAmount'] = True
        file.write_text(json.dumps(data))
        snapshot = self.snapshot()
        with self.assertRaises(ValueError): g.generate(self.root)
        self.assertEqual(snapshot, self.snapshot())

    def test_duplicate_fields_and_unsupported_types_fail(self):
        file = self.root / g.SOURCE / 'JSON/schema.json'
        original = json.loads(file.read_text())
        for change in ('duplicate', 'unsupported', 'escape'):
            schema = json.loads(json.dumps(original))
            if change == 'duplicate': schema['records'][0]['fields'].append(schema['records'][0]['fields'][0])
            if change == 'unsupported': schema['records'][0]['fields'][0]['type'] = 'Dictionary<string, int>'
            if change == 'escape': schema['tables'][0]['file'] = '../levels.json'
            file.write_text(json.dumps(schema))
            with self.assertRaises(ValueError): g.render(self.root)


    def test_mixed_sources_reject_conflicts_missing_tool_and_unsafe_names(self):
        file = self.root / g.SOURCE / 'JSON/schema.json'
        schema = json.loads(file.read_text())
        for entry in [schema['tables'][0], schema['localization']]:
            entry['excel'] = 'levels.xlsx'
            file.write_text(json.dumps(schema))
            with self.assertRaisesRegex(ValueError, 'per-table'):
                g.generate(self.root)
            del entry['excel']
        for invalid in ['mixed', 'csv', None]:
            schema['sourceMode'] = invalid
            file.write_text(json.dumps(schema))
            with self.assertRaisesRegex(ValueError, 'sourceMode'):
                g.render(self.root)
        del schema['sourceMode']
        file.write_text(json.dumps(schema))
        stray = file.parent.parent / 'Luban/Excels/Tables/A-Test-测试.xlsx'
        stray.parent.mkdir(parents=True, exist_ok=True)
        stray.touch()
        with self.assertRaisesRegex(ValueError, 'Mixed'):
            g.generate(self.root)
        stray.unlink()
        tools = file.parent.parent / 'Luban/Tools'
        with mock.patch.object(g.excel_adapter(), 'TOOLS', tools):
            (tools / 'ExcelDataReader.dll').write_bytes(b'corrupt')
            with self.assertRaisesRegex(ValueError, 'ExcelDataReader.dll'):
                g.excel_adapter().bundled_luban()
            (tools / 'ExcelDataReader.dll').unlink()
            with self.assertRaisesRegex(ValueError, 'ExcelDataReader.dll'):
                g.excel_adapter().bundled_luban()
        with self.assertRaises(ValueError):
            g.excel_adapter().row_name(Path('../escape.xlsx'))

    def test_json_localization_is_a_source_and_runtime_edit_is_drift(self):
        source = self.root / g.SOURCE / 'JSON/Localization/loc_en.json'
        output = self.root / g.DATA / 'Configs/Localization/loc_en.json'
        texts = json.loads(source.read_text())
        texts['entries'][0]['value'] = 'Updated'
        source.write_text(json.dumps(texts))
        self.assertIn(output.relative_to(self.root).as_posix(), g.generate(self.root, check=True))
        g.generate(self.root)
        self.assertEqual(source.read_bytes(), output.read_bytes())
        output.write_text('{}')
        self.assertTrue(g.generate(self.root, check=True))
        texts['entries'].pop()
        source.write_text(json.dumps(texts))
        with self.assertRaisesRegex(ValueError, 'language keys'):
            g.generate(self.root)

    def test_invalid_graph_fails_before_write(self):
        file = self.root / g.SOURCE / 'JSON/previews.json'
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
        file = self.root / g.SOURCE / 'JSON/schema.json'
        schema = json.loads(file.read_text())
        schema.pop('enums')
        scalar = {'LevelConfigEntry', 'ShopOfferConfig', 'LocalizationEntryDto'}
        schema['records'] = [r for r in schema['records'] if r['name'] in scalar]
        for table in list(schema['tables']):
            if table['row'] not in scalar:
                (file.parent / table['file']).unlink()
                schema['tables'].remove(table)
        for table in schema['tables']:
            del table['key']
        file.write_text(json.dumps(schema))
        outputs = g.render(self.root)
        self.assertNotIn('FindByKey', outputs[g.GENERATED / 'GameConfigTables.cs'])

    def test_group_projection_on_nested_json(self):
        file = self.root / g.SOURCE / 'JSON/schema.json'
        schema = json.loads(file.read_text())
        preview = next(t for t in schema['tables'] if t['row'] == 'RewardPreview')
        preview['server'] = True
        fields = next(r['fields'] for r in schema['records'] if r['name'] == 'PreviewItem')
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
        dll = g.excel_adapter().bundled_luban()
        self.assertEqual(REPO / g.SOURCE / 'Luban/Tools/Luban.dll', dll)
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
        file = self.root / g.SOURCE / 'JSON/schema.json'
        schema = json.loads(file.read_text())
        entries = json.loads((file.parent / 'Localization/loc_en.json').read_text())['entries']
        localization_keys = [row['key'] for row in entries]
        expected = g.render(self.root)
        # A delimiter collision must never publish a lossy workbook.
        preview_file = file.parent / 'previews.json'
        original = preview_file.read_text()
        preview_file.write_text(original.replace('"coin"', '"coin,extra"'))
        with self.assertRaises(ValueError):
            prepare_excel.switch(self.root, 'excel')
        self.assertFalse(list((self.root / g.SOURCE).rglob('*.xlsx')))
        preview_file.write_text(original)
        before = self.snapshot()
        original_open = Path.open
        def fail_write(path, *args, **kwargs):
            if path.name.startswith('B-ShopOfferConfig-') and path.parent == (file.parent.parent / 'Luban/Excels/Tables').resolve():
                raise OSError('simulated write failure')
            return original_open(path, *args, **kwargs)
        with mock.patch.object(Path, 'open', fail_write), self.assertRaisesRegex(OSError, 'simulated'):
            prepare_excel.switch(self.root, 'excel')
        self.assertEqual(before, self.snapshot())
        # A designer editing JSON during conversion must not lose the edit.
        write_books = prepare_excel.write_workbooks
        def concurrent_change(*args):
            write_books(*args)
            preview_file.write_text(original + ' ')
        with mock.patch.object(prepare_excel, 'write_workbooks', concurrent_change):
            with self.assertRaisesRegex(ValueError, 'changed during'):
                prepare_excel.switch(self.root, 'excel')
        self.assertEqual(original + ' ', preview_file.read_text())
        preview_file.write_text(original)
        prepare_excel.switch(self.root, 'excel')
        self.assertFalse(file.parent.exists())
        self.assertFalse(list(file.parent.rglob('*.json')))
        books = file.parent.parent / 'Luban/Excels'
        self.assertEqual(8, len(list(books.rglob('*.xlsx'))))
        for name, first, count in [('Tables/A-LevelConfigEntry-关卡.xlsx', 1, 5),
                                   ('Tables/B-ShopOfferConfig-商店.xlsx', 'coin_pack_small', 3),
                                   ('Tables/C-RewardPreview-奖励预览.xlsx', 'preview_01', 1),
                                   ('Tables/D-ResultAdRule-result_ads.xlsx', 'default', 1),
                                   ('Local/L-Localization-文本.xlsx', 'operation.pending', len(localization_keys))]:
            sheet = openpyxl.load_workbook(books / name).active
            self.assertEqual(['##var', '##type', '##group', '##'], [sheet.cell(i, 1).value for i in range(1, 5)])
            self.assertEqual('B5', sheet.freeze_panes)
            self.assertEqual(count + 4, sheet.max_row)
            self.assertEqual(first, sheet['B5'].value)
            if name.startswith('Tables/D-'):
                self.assertEqual(3, sheet['C5'].value)
            if name.startswith('Local/'):
                self.assertEqual(localization_keys, [cell.value for cell in sheet['B'][4:]])
            self.assertTrue(all(c.value for c in sheet[4][1:]))
        missing = books / 'Local/L-Localization-文本.xlsx'
        missing.rename(missing.with_suffix('.tmp'))
        with self.assertRaisesRegex(ValueError, 'Missing Excel localization'):
            g.render(self.root)
        missing.with_suffix('.tmp').rename(missing)
        preview_file.parent.mkdir(exist_ok=True)
        preview_file.write_text(original)
        with self.assertRaisesRegex(ValueError, 'Mixed'):
            g.generate(self.root)
        preview_file.unlink()
        outputs = g.render(self.root)
        for path, text in outputs.items():
            if path.suffix == '.json':
                before = expected.get(path, (self.root / path).read_text())
                self.assertEqual(json.loads(before), json.loads(text), path)
            else:
                self.assertEqual(expected[path], text, path)
        self.assertEqual([], g.generate(self.root))
        snapshot = self.snapshot()
        self.assertEqual([], g.generate(self.root, check=True))
        self.assertEqual(snapshot, self.snapshot())
        # Verify edits flow from the workbook, including client/server projections.
        # Native definition sheets are live. No JSON schema is present during any of these edits.
        enum_path = books / '__enums__.xlsx'
        enum_book = openpyxl.load_workbook(enum_path)
        enum_book.active.append([None] * 7 + ['Special', None, 2])
        enum_book.save(enum_path)
        item_path = books / 'Tables/D-Price-价格.xlsx'
        item_book = openpyxl.Workbook()
        for row in [['##var', 'id', 'cost'], ['##type', 'string', 'long'],
                    ['##group', None, None], ['##', '编号', '价格'], [None, 'item', 12]]:
            item_book.active.append(row)
        item_book.save(item_path)
        added = g.render(self.root)
        dto = added[g.GENERATED / 'GameConfigTables.cs']
        self.assertIn('@Special = 2', dto)
        self.assertIn('class @TbPrice', dto)
        self.assertEqual(12, json.loads(added[g.DATA / 'Configs/Tables/Price.json'])['rows'][0]['cost'])
        item_path.unlink()
        definitions = openpyxl.load_workbook(books / '__tables__.xlsx')
        definitions['#HCGF']['I2'] = True
        definitions.save(books / '__tables__.xlsx')
        xlsx = books / 'Tables/A-LevelConfigEntry-关卡.xlsx'
        book = openpyxl.load_workbook(xlsx)
        book.active['C3'] = 'c'
        book.active['F3'] = 's'
        for address, invalid, message in [('B2', 'bogus', 'Unsupported'), ('B3', 'x', '##group'),
                                          ('B4', None, 'description'), ('A2', None, 'header')]:
            original_cell = book.active[address].value
            book.active[address] = invalid
            book.save(xlsx)
            with self.assertRaisesRegex(ValueError, message):
                g.render(self.root)
            book.active[address] = original_cell
        # Excel headers alone are authoritative, including new fields and changed types.
        book.active['D2'] = 'long'
        for i, value in enumerate(['rank', 'int', None, '等级', 1, 2, 3, 4, 5], 1):
            book.active.cell(i, 7, value)
        book.save(xlsx)
        expanded = g.render(self.root)
        code = expanded[g.GENERATED / 'GameConfigTables.cs']
        self.assertIn('public long @bossHp', code)
        self.assertIn('public int @rank', code)
        self.assertEqual(1, json.loads(expanded[g.DATA / 'Configs/Tables/levels.json'])['levels'][0]['rank'])
        book.active.delete_cols(7)
        book.active['D2'] = 'int'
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
        with self.assertRaisesRegex(ValueError, '##type'):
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

        book.active['B5'] = 1
        book.save(xlsx)
        ad_path = books / 'Tables/D-ResultAdRule-result_ads.xlsx'
        ad_book = openpyxl.load_workbook(ad_path)
        ad_book.active['C5'] = 6
        ad_book.save(ad_path)
        ad_output = g.DATA / 'Configs/Tables/result_ads.json'
        self.assertEqual(6, json.loads(g.render(self.root)[ad_output])['rules'][0]['multiplier'])
        loc_book = openpyxl.load_workbook(missing)
        loc_book.active['C5'] = 'Changed translation'
        loc_book.save(missing)
        prepare_excel.switch(self.root, 'json')
        self.assertFalse(list((self.root / g.SOURCE).rglob('*.xlsx')))
        self.assertTrue(file.is_file())
        restored = json.loads((file.parent / 'levels.json').read_text())['levels'][0]
        self.assertEqual(6, json.loads((self.root / ad_output).read_text())['rules'][0]['multiplier'])
        self.assertEqual(123, restored['bossHp'])
        self.assertEqual(50, restored['rewardCoins'])
        self.assertEqual('=literal', restored['bossNameKey'])
        loc = self.root / g.DATA / 'Configs/Localization/loc_en.json'
        self.assertEqual('Changed translation', json.loads(loc.read_text())['entries'][0]['value'])
        self.assertEqual([], g.generate(self.root, check=True))


if __name__ == '__main__': unittest.main()
