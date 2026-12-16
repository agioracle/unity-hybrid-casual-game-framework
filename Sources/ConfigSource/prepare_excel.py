#!/usr/bin/env python3
"""Switch the whole game between JSON and Excel authoring after a validated round trip."""
import argparse
import hashlib
import json
import shutil
import tempfile
from pathlib import Path

import export_configs as config

if __name__ == '__main__':
    try:
        config.require_game(config.ROOT)
    except ValueError as error:
        raise SystemExit(str(error))

import openpyxl
from openpyxl.styles import Alignment, Font, PatternFill


def write(path, fields, rows):
    book = openpyxl.Workbook()
    sheet = book.active
    sheet.title = 'Data'
    sheet.freeze_panes = 'B5'
    sheet.column_dimensions['A'].width = 14
    headers = config.excel_adapter().headers(fields)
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


def definition_book(path, rows, extra=None):
    book = openpyxl.Workbook()
    for name, data in [('Sheet1', rows), *(extra or {}).items()]:
        sheet = book.active if name == 'Sheet1' else book.create_sheet(name)
        for row in data:
            sheet.append(row)
        sheet.freeze_panes = 'B4' if name == 'Sheet1' else 'B2'
        for col in sheet.columns:
            sheet.column_dimensions[col[0].column_letter].width = min(50, max(14, max(len(str(c.value or '')) for c in col) + 3))
            for c in col:
                if isinstance(c.value, str):
                    c.data_type = 's'
                if c.row < (4 if name == 'Sheet1' else 2):
                    c.font = Font(bold=True, color='FFFFFF')
                    c.fill = PatternFill('solid', fgColor='17365D')
    if path.name == '__beans__.xlsx':
        book.active.merge_cells('J1:P1')
    elif path.name == '__enums__.xlsx':
        book.active.merge_cells('H1:L1')
    book.save(path)


def write_definitions(base, schema):
    adapter = config.excel_adapter()
    tables = {t['row']: t for t in schema['tables']}
    if len(tables) != len(schema['tables']):
        raise ValueError('GameFrameX requires a distinct row type per workbook')
    loc = schema['localization']
    bindings = [adapter.BINDING_KEYS]
    options = [('record', 'field', 'default', 'ref')]
    languages = [('language', 'field', 'file')]
    for binding in loc['bindings']:
        languages.append([binding[k] for k in languages[0]])
    beans = [
        ['##var', 'full_name', 'parent', 'valueType', 'sep', 'alias', 'comment', 'group', 'tags', '*fields'],
        ['##var'] + [None] * 8 + ['name', 'alias', 'type', 'group', 'comment', 'tags', 'variants'],
        ['##', '结构体名称', None, None, '分隔符'] + [None] * 4 + ['字段名', '别名', '类型', '分组', '说明'],
    ]
    for record in schema['records']:
        name = record['name']
        binding = tables.get(name, dict(row=name))
        if name == loc['row']:
            binding = dict(loc, file='@localization')
        bindings.append([binding.get(k) for k in adapter.BINDING_KEYS])
        for i, f in enumerate(record['fields']):
            if name not in tables:
                group = {'both': None, 'client': 'c', 'server': 's'}[f.get('group', 'both')]
                beans.append([None, name if i == 0 else None, None, None, ',' if i == 0 else None,
                              None, None, None, None, f['name'], None, adapter.luban_type(f), group, f.get('description')])
            default = f.get('default')
            if default not in (None, '', False, []) or 'ref' in f:
                if f['type'] == 'long':
                    default = str(default)
                options.append([name, f['name'], default, f.get('ref')])
    enums = [
        ['##var', 'full_name', 'flags', 'unique', 'group', 'comment', 'tags', '*items'],
        ['##var'] + [None] * 6 + ['name', 'alias', 'value', 'comment', 'tags'],
        ['##', '枚举名称'] + [None] * 5 + ['成员名', '别名', '值', '说明'],
    ]
    for name, members in schema.get('enums', {}).items():
        for i, (member, value) in enumerate(members.items()):
            enums.append([None, name if i == 0 else None, None, True if i == 0 else None,
                          None, None, None, member, None, value])
    # The native importer discovers tables by filename. It skips sheets beginning with '#'.
    definition_book(base / '__tables__.xlsx', [
        ['##var', 'full_name', 'value_type', 'read_schema_from_file', 'input', 'index',
         'mode', 'group', 'comment', 'tags', 'output'],
        ['##', '表名', '记录类型', '从工作簿读取定义', '数据文件', '主键', '模式', '分组', '说明'],
        ['##', '普通数据表由 gameframex 导入器自动发现'],
    ], {'#HCGF': bindings, '#FieldOptions': options, '#Languages': languages})
    definition_book(base / '__beans__.xlsx', beans)
    definition_book(base / '__enums__.xlsx', enums)


def write_workbooks(source, schema, data, translations):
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

    base = source / config.excel_adapter().EXCEL
    base.mkdir(parents=True)
    write_definitions(base, schema)
    labels = {'levels.json': '关卡', 'shop.json': '商店', 'previews.json': '奖励预览'}
    for i, t in enumerate(schema['tables']):
        label = labels.get(t['file'], Path(t['file']).stem)
        path = base / 'Tables' / f"{chr(65 + i % 26)}-{t['row']}-{label}.xlsx"
        if 'key' not in t:
            raise ValueError('Excel requires a key: ' + t['name'])
        fields = records[t['row']]
        rows = [[cell(row[f['name']], f['type']) for f in fields] for row in data[t['name']]]
        write(path, fields, rows)
    columns = list(translations.values())
    rows = [[key, *(lang[key] for lang in columns)] for key in columns[0]]
    write(base / 'Local/L-Localization-文本.xlsx', config.excel_adapter().localization_fields(schema['localization']), rows)


def language_data(root, loc, outputs):
    languages = {}
    for binding in loc['bindings']:
        path = config.DATA / 'Configs/Localization' / binding['file']
        text = outputs[path] if path in outputs else (root / path).read_text()
        obj = json.loads(text)
        rows = obj[loc['member']]
        if set(obj) != {loc['member']} or any(set(row) != {'key', 'value'} for row in rows):
            raise ValueError('Unexpected localization fields: ' + binding['file'])
        entries = {r['key']: r['value'] for r in rows}
        if not entries or len(entries) != len(rows) or (languages and entries.keys() != next(iter(languages.values())).keys()):
            raise ValueError('Empty, duplicate or mismatched localization keys')
        languages[binding['file']] = entries
    if not languages:
        raise ValueError('Missing localization bindings')
    return languages


def publish(root, stage, old_paths, new_paths, outputs):
    # Keep the current inputs until all projections and the replacement schema are ready.
    changes = {config.SOURCE / p: None for p in old_paths}
    for path in new_paths:
        target = config.SOURCE / path
        if (root / target).exists():
            raise FileExistsError(root / target)
        changes[target] = (stage / target).read_bytes()
    changes.update({path: text.encode('utf-8') for path, text in outputs.items()})
    backup = stage.parent / 'previous'
    touched = []
    try:
        for relative, value in changes.items():
            path = root / relative
            if path.is_symlink() or path.resolve() != path:
                raise ValueError(f'Refusing linked config path: {path}')
            if path.exists() and path.read_bytes() == value:
                continue
            saved = backup / relative
            if path.exists():
                saved.parent.mkdir(parents=True, exist_ok=True)
                path.replace(saved)
            touched.append(relative)
            if value is not None:
                path.parent.mkdir(parents=True, exist_ok=True)
                with path.open('xb') as stream:
                    stream.write(value)
    except BaseException:
        for relative in reversed(touched):
            if (backup / relative).exists():
                (backup / relative).replace(root / relative)
            else:
                (root / relative).unlink(missing_ok=True)
        raise


def fingerprint(source, paths):
    return {p: hashlib.sha256((source / p).read_bytes()).digest() for p in paths}


def switch(root, mode):
    if mode not in ('excel', 'json'):
        raise ValueError('Expected excel or json')
    root = root.resolve()
    source = root / config.SOURCE
    current, old_paths = config.inputs(source)
    before = fingerprint(source, old_paths)
    outputs, data, schema = config.build(root)
    if current == mode:
        return
    translations = language_data(root, schema['localization'], outputs)
    with tempfile.TemporaryDirectory(prefix='.config-switch-', dir=source.parent) as tmp:
        stage = Path(tmp) / 'next'
        destination = stage / config.SOURCE
        destination.mkdir(parents=True)
        # Preserve current Unity GUIDs and bring the latest Excel translations back to JSON.
        for path in (config.DATA, config.GENERATED):
            shutil.copytree(root / path, stage / path)
        if (source / 'registration.enabled').is_file():
            shutil.copy2(source / 'registration.enabled', destination)
        if mode == 'excel':
            write_workbooks(destination, schema, data, translations)
        else:
            folder = destination / 'JSON'
            (folder / 'Localization').mkdir(parents=True)
            (folder / 'schema.json').write_text(config.pretty(schema))
            for table in schema['tables']:
                (folder / table['file']).write_text(config.pretty({table['member']: data[table['name']]}))
            for file in translations:
                (folder / 'Localization' / file).write_text(outputs[config.DATA / 'Configs/Localization' / file])
        _, new_paths = config.inputs(destination)
        generated, restored, target_schema = config.build(stage)
        if restored != data or language_data(stage, target_schema['localization'], generated) != translations:
            raise ValueError('Source conversion changed table values or translations')
        for path, text in outputs.items():
            if path.suffix in ('.cs', '.asset', '.meta') and text != generated.get(path):
                raise ValueError(f'Conversion changed a generated contract: {path}')
        if fingerprint(source, config.inputs(source)[1]) != before:
            raise ValueError('Config inputs changed during conversion. Retry after saving all files.')
        publish(root, stage, old_paths, new_paths, generated)
        # Remove only empty directories from the old input tree, never tools or unrelated files.
        base = source / ('JSON' if current == 'json' else 'Luban/Excels')
        for folder in {source / path.parent for path in old_paths} - {base}:
            if not any(folder.iterdir()):
                folder.rmdir()
        if not any(base.iterdir()):
            base.rmdir()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--to', required=True, choices=('excel', 'json'))
    args = parser.parse_args()
    try:
        switch(config.ROOT, args.to)
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.error(str(error))
    print(json.dumps({'status': 'Passed', 'sourceMode': args.to}))
