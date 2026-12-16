#!/usr/bin/env python3
"""Create optional workbooks from the current JSON sources, without changing ownership."""
import argparse
import json
import shutil
import tempfile
from pathlib import Path
import openpyxl
from openpyxl.styles import Alignment, Font, PatternFill

import export_configs as config


def write(path, fields, rows):
    book = openpyxl.Workbook()
    sheet = book.active
    sheet.title = 'Data'
    sheet.freeze_panes = 'B5'
    sheet.column_dimensions['A'].width = 14
    headers = config.luban_input.headers(fields)
    for i, (header, color) in enumerate(zip(headers, ('17365D', 'DCEAF7', 'E0F2EF', 'FFF1CC')), 1):
        sheet.row_dimensions[i].height = 32 if i == 4 else 23
        for j, value in enumerate(header, 1):
            cell = sheet.cell(i, j, value)
            cell.data_type = 's'
            cell.font = Font(bold=i == 1 or j == 1, color='FFFFFF' if i == 1 else '17365D')
            cell.fill = PatternFill('solid', fgColor=color)
            cell.alignment = Alignment(vertical='center', wrap_text=True)
    for j, field in enumerate(fields, 2):
        width = max(21, len(headers[1][j - 1]) + 4, len(headers[3][j - 1]) * 2 + 3)
        if field['type'] == 'string':
            width = max(width, min(64, max((len(str(r[j - 2])) for r in rows), default=0) + 4))
        sheet.column_dimensions[openpyxl.utils.get_column_letter(j)].width = width
    for i, values in enumerate(rows, len(headers) + 1):
        for j, value in enumerate(values, 2):
            cell = sheet.cell(i, j, value)
            if isinstance(value, str):
                cell.data_type = 's'  # Literal text, including leading = signs.
                cell.alignment = Alignment(wrap_text=True, vertical='center')
    path.parent.mkdir(exist_ok=True, parents=True)
    with path.open('xb') as stream:
        book.save(stream)


def prepare(root, selected):
    source = root / config.SOURCE
    schema = json.loads((source / 'schema.json').read_text())
    tables = {t['name']: t for t in schema['tables']}
    records = {r['name']: r['fields'] for r in schema['records']}
    def cell(value, kind):
        if kind.endswith('[]'):
            return '|'.join(str(cell(v, config.element(kind))) for v in value)
        if kind in records:
            return ','.join(str(cell(value[f['name']], f['type'])) for f in records[kind])
        if kind in schema.get('enums', {}):
            return next(k for k, v in schema['enums'][kind].items() if v == value)
        if kind == 'long' and abs(value) >= 10**15:
            return str(value)
        return value
    config.render(root)
    jobs, expected = {}, {}
    for name in selected:
        if name == 'Localization':
            loc = schema['localization']
            if 'excel' in loc:
                raise ValueError('Already managed by Excel')
            languages = {}
            for b in loc['bindings']:
                data = root / config.DATA / 'Configs/Localization' / b['file']
                rows = json.loads(data.read_text())[loc['member']]
                entries = {r['key']: r['value'] for r in rows}
                if len(entries) != len(rows) or (languages and entries.keys() != next(iter(languages.values())).keys()):
                    raise ValueError('Duplicate or mismatched localization keys')
                languages[b['language']] = entries
            loc['excel'] = 'Localization.xlsx'
            translations = {b['file']: languages[b['language']] for b in loc['bindings']}
            jobs['Localization.xlsx'] = (config.luban_input.localization_fields(loc), [
                [key, *(d[key] for d in languages.values())] for key in next(iter(languages.values()))])
        else:
            t = tables[name]
            if 'excel' in t or 'key' not in t:
                raise ValueError('Expected a keyed JSON table: ' + name)
            rows = json.loads((source / t['file']).read_text())[t['member']]
            fields = records[t['row']]
            expected[name] = rows
            t['excel'] = Path(t['file']).stem + '.xlsx'
            jobs[t['excel']] = (fields,
                [[cell(row[f['name']], f['type']) for f in fields] for row in rows])
    for name in jobs:
        path = config.luban_input.workbook(source, name)
        if path.exists():
            raise FileExistsError(path)
    # Never offer a workbook that would silently change IDs, delimiters or numeric precision.
    with tempfile.TemporaryDirectory(prefix='hcgf-prepare-') as directory:
        stage = Path(directory)
        for name, (fields, rows) in jobs.items():
            write(config.luban_input.workbook(stage, name), fields, rows)
        for entry in [*tables.values(), schema['localization']]:
            if 'excel' in entry and entry['excel'] not in jobs:
                shutil.copyfile(config.luban_input.workbook(source, entry['excel']),
                                config.luban_input.workbook(stage, entry['excel']))
        exported, localized = config.luban_input.load(stage, schema)
        for name, original in expected.items():
            if exported[name] != original:
                raise ValueError(f'{name}: Excel round trip changed values. Keep the JSON source.')
        if 'Localization' in selected and translations != localized:
            raise ValueError('Excel round trip changed translations. Keep the JSON source.')
        for name in jobs:
            path = config.luban_input.workbook(source, name)
            path.parent.mkdir(exist_ok=True, parents=True)
            with path.open('xb') as output:
                output.write(config.luban_input.workbook(stage, name).read_bytes())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tables', nargs='+', help='Schema table names or Localization')
    prepare(config.ROOT, parser.parse_args().tables)
