"""Optional Excel adapter. No .NET or spreadsheet package needed for JSON builds."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

VERSION = '5.1.0+4a0f0310d6465f02b77c82e947df2804a6cd4881'


TOOLS = Path(__file__).resolve().parent / 'Tools'


def bundled_luban():
    # Workbook preparation uses a temporary source tree. Resolve the compiler
    # relative to this adapter so generated games also run independently.
    hashes = json.loads((TOOLS / 'sha256.json').read_text())
    if 'Luban.dll' not in hashes:
        raise ValueError('Missing Luban.dll in the bundled tool manifest')
    for name, expected in hashes.items():
        path = TOOLS / name
        if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != expected:
            raise ValueError(f'Missing or modified Luban dependency: {name}')
    return TOOLS / 'Luban.dll'


EXCEL = Path('Luban/Excels')
DEFINITIONS = ('__tables__.xlsx', '__beans__.xlsx', '__enums__.xlsx')
BINDING_KEYS = ('row', 'name', 'member', 'file', 'constant', 'location', 'manifestField', 'key', 'server')


def validate_paths(paths):
    for name in DEFINITIONS:
        if EXCEL / name not in paths:
            raise ValueError(f'Missing Excel definition: {name}')
    for p in paths:
        if p.parent == EXCEL and p.name in DEFINITIONS:
            continue
        if p.parent not in (EXCEL / 'Tables', EXCEL / 'Local'):
            raise ValueError(f'Unexpected Excel source: {p}')
        row_name(p)


def row_name(path):
    match = re.fullmatch(r'[A-Za-z0-9]-([A-Za-z_][A-Za-z0-9_]*)-[^/]+[.]xlsx', path.name)
    if not match:
        raise ValueError(f'Expected A-RowName-Description.xlsx: {path}')
    return match[1]


def read_sheets(path):
    try:
        import openpyxl
    except ImportError as exc:
        raise ValueError('Excel requires openpyxl==3.1.5') from exc
    from zipfile import BadZipFile
    try:
        book = openpyxl.load_workbook(path, read_only=True, keep_links=False)
    except BadZipFile as exc:
        raise ValueError(f'Invalid workbook: {path}') from exc
    try:
        return {s.title: list(s.values) for s in book}
    finally:
        book.close()


def sheet_rows(sheets, name, columns):
    rows = sheets.get(name, [])
    if not rows:
        return []
    if tuple(rows[0]) != tuple(columns):
        raise ValueError(f'Invalid columns in {name}')
    return [dict(zip(columns, row)) for row in rows[1:] if any(v is not None for v in row)]


def definitions(sheets, first_item, width):
    for name, rows in sheets.items():
        if name.startswith('#'):
            continue
        owner = None
        for raw in rows:
            row = list(raw) + [None] * width
            if str(row[0]).startswith('##') or not any(v is not None for v in row):
                continue
            if row[1]:
                owner = row[1]
            if not owner or not row[first_item]:
                raise ValueError(f'Invalid definition in {name}: {raw}')
            yield owner, row


def field_type(kind):
    if not isinstance(kind, str):
        raise ValueError('Expected a Luban type in ##type')
    prefix = '(list#sep=|),'
    return kind[len(prefix):] + '[]' if kind.startswith(prefix) else kind


def field(name, kind, group, description, enums):
    kind = field_type(kind)
    f = dict(name=name, type=kind)
    defaults = {'int': 0, 'long': 0, 'float': 0, 'string': '', 'bool': False}
    if kind in defaults:
        f['default'] = defaults[kind]
    if kind in enums:
        f['default'] = next(iter(enums[kind]))
    if group in ('c', 's'):
        f['group'] = 'client' if group == 'c' else 'server'
    elif group not in ('c,s', None, ''):
        raise ValueError(f'Invalid ##group for {name}: {group}')
    if description:
        f['description'] = description
    return f


def columns(path, enums):
    import openpyxl
    book = openpyxl.load_workbook(path, read_only=True, keep_links=False)
    try:
        if len(book.sheetnames) != 1:
            raise ValueError(f'{path.name}: expected one data sheet')
        rows = list(book.active.iter_rows(max_row=4, values_only=True))
        if [r[0] for r in rows] != ['##var', '##type', '##group', '##']:
            raise ValueError(f'{path.name}: expected four header rows')
        if any(not isinstance(name, str) or not name for name in rows[0][1:]):
            raise ValueError(f'{path.name}: invalid columns')
        return [field(*values, enums) for values in list(zip(*rows))[1:]]
    finally:
        book.close()


def read_schema(source, paths):
    """Read native Luban definitions and data headers. Only Unity-specific bindings are supplemental."""
    base = source / EXCEL
    tables = read_sheets(base / '__tables__.xlsx')
    enums = {}
    for name, row in definitions(read_sheets(base / '__enums__.xlsx'), 7, 12):
        members = enums.setdefault(name, {})
        if row[7] in members:
            raise ValueError(f'Duplicate enum member: {name}.{row[7]}')
        members[row[7]] = int(row[9]) if isinstance(row[9], str) else row[9]
    records = {}
    for name, row in definitions(read_sheets(base / '__beans__.xlsx'), 9, 16):
        records.setdefault(name, []).append(field(row[9], row[11], row[12], row[13], enums))
    bindings = sheet_rows(tables, '#HCGF', BINDING_KEYS)
    order = [b['row'] for b in bindings]
    if len(order) != len(set(order)):
        raise ValueError('Duplicate HCGF binding')
    by_row = {b['row']: {k: v for k, v in b.items() if v is not None} for b in bindings}
    loc_rows = [b for b in by_row.values() if b.get('file') == '@localization']
    if len(loc_rows) > 1:
        raise ValueError('Multiple localization DTOs in #HCGF')
    if loc_rows:
        loc = loc_rows[0]
        loc.pop('file')
    else:
        loc = dict(name='LocalizationTableDto', row='LocalizationEntryDto', member='entries')
        records.setdefault(loc['row'], [dict(name=n, type='string', default='') for n in ('key', 'value')])
    languages = sheet_rows(tables, '#Languages', ('language', 'field', 'file'))
    language_map = {b['language']: b for b in languages}
    if len(language_map) != len(languages):
        raise ValueError('Duplicate localization binding')
    data_tables = {}
    for path in paths:
        if path.parent == EXCEL:
            continue
        name = row_name(path)
        fields = columns(source / path, enums)
        if path.parent.name == 'Local':
            if name != 'Localization' or 'bindings' in loc or not fields or fields[0]['name'] != 'key':
                raise ValueError('Expected one Local/L-Localization-*.xlsx with key first')
            loc['bindings'] = []
            for f in fields[1:]:
                lang = f['name']
                b = language_map.get(lang, dict(language=lang, field='loc' + lang.title() + 'Json', file='loc_' + lang + '.json'))
                loc['bindings'].append(dict(b, description=f.get('description', lang)))
            continue
        if name in records or not fields:
            raise ValueError(f'Duplicate or empty Excel record: {name}')
        records[name] = fields
        binding = by_row.get(name)
        if binding is None:
            binding = dict(name='Tb' + name, row=name, member='rows', file=name + '.json',
                           constant=name + 'Location', location='Configs/Tables/' + name,
                           manifestField=name + 'Json', key=fields[0]['name'])
        data_tables[name] = binding
    if 'bindings' not in loc:
        raise ValueError('Missing Excel localization workbook')
    if set(language_map) - {b['language'] for b in loc['bindings']}:
        raise ValueError('Missing language column referenced by #Languages')
    for name in order:
        if name not in records or (by_row[name].get('file') and name not in data_tables):
            raise ValueError(f'Missing Excel record for {name}')
    for option in sheet_rows(tables, '#FieldOptions', ('record', 'field', 'default', 'ref')):
        f = next((f for f in records.get(option['record'], []) if f['name'] == option['field']), None)
        if f is None:
            raise ValueError(f'Unknown field option: {option}')
        if option['default'] is not None:
            f['default'] = int(option['default']) if f['type'] == 'long' else option['default']
        if option['ref']:
            f['ref'] = option['ref']
    order += [name for name in records if name not in order]
    return dict(version=1, records=[dict(name=n, fields=records[n]) for n in order],
                tables=[data_tables[n] for n in order if n in data_tables], localization=loc, enums=enums)


def localization_fields(loc):
    return [dict(name='key', type='string', description='本地化键', group='client')] + [
        dict(name=b['language'], type='string', description=b.get('description', b['language']),
             group='client') for b in loc['bindings']]


def luban_type(field):
    kind = field['type']
    return '(list#sep=|),' + kind[:-2] if kind.endswith('[]') else kind


def headers(fields):
    groups = {'client': 'c', 'server': 's', 'both': 'c,s'}
    return [
        ['##var', *(f['name'] for f in fields)],
        ['##type', *(luban_type(f) for f in fields)],
        ['##group', *(groups[f.get('group', 'both')] for f in fields)],
        ['##', *(f.get('description', f['name']) for f in fields)],
    ]


def validate_workbook(path, fields):
    # Luban tolerates unknown columns and can coerce empty numbers to zero.
    # Reject these before a typo changes prices or silently drops designer data.
    try:
        import openpyxl
    except ImportError as exc:
        raise ValueError('Excel input requires openpyxl==3.1.5') from exc
    from zipfile import BadZipFile
    try:
        book = openpyxl.load_workbook(path, read_only=True, keep_links=False)
    except BadZipFile as exc:
        raise ValueError(f'Invalid Excel workbook: {path.name}') from exc
    try:
        if len(book.sheetnames) != 1:
            raise ValueError(f'{path.name}: expected one data sheet')
        rows = book.active.iter_rows()
        header = tuple(cell.value for cell in next(rows, ()))
        types = {f['name']: f['type'] for f in fields}
        if not header or header[0] != '##var' or len(header) != len(types) + 1 or set(header[1:]) != set(types):
            raise ValueError(f'{path.name}: expected ##var and columns {list(types)}')
        by_name = {f['name']: f for f in fields}
        expected = headers([by_name[key] for key in header[1:]])
        for i, spec in enumerate(expected[1:], 2):
            cells = next(rows, ())
            if not cells or cells[0].value != spec[0]:
                raise ValueError(f'{path.name}:A{i}: expected {spec[0]} header')
            for cell, value, key in zip(cells[1:], spec[1:], header[1:]):
                if spec[0] == '##':
                    if cell.data_type in ('f', 'e') or not isinstance(cell.value, str) or not cell.value.strip():
                        raise ValueError(f'{path.name}: expected description for {key}')
                elif spec[0] == '##group' and cell.value in ('c', 's', 'c,s', None, ''):
                    continue
                elif cell.value != value:
                    raise ValueError(f'{path.name}:{i}: {spec[0]} for {key} must be {value}')
        count = 0
        for i, cells in enumerate(rows, len(expected) + 1):
            row = tuple(cell.value for cell in cells)
            if all(v is None for v in row) or str(row[0]).startswith('##'):
                continue
            if row[0] is not None:
                raise ValueError(f'{path.name}:{i}: first column must be empty')
            for key, cell in zip(header[1:], cells[1:]):
                # ExcelDataReader uses cached formula results, which may be missing or stale.
                if cell.data_type in ('f', 'e'):
                    raise ValueError(f'{path.name}:{cell.coordinate}: expected a literal value for {key}')
                value = cell.value
                kind = types[key]
                if value is None and (kind == 'string' or kind.endswith('[]')):
                    continue
                if kind in ('int', 'long') and isinstance(value, str) and re.fullmatch(r'-?[0-9]+', value):
                    continue
                if kind == 'long' and type(value) is int and abs(value) >= 10**15:
                    raise ValueError(f'{path.name}:{i}: store long {key} as text')
                if (value is None or
                        (kind in ('int', 'long') and type(value) is not int) or
                        (kind == 'float' and type(value) not in (int, float)) or
                        (kind == 'string' and not isinstance(value, str)) or
                        (kind == 'bool' and type(value) is not bool)):
                    raise ValueError(f'{path.name}:{i}: expected {kind} for {key}')
            count += 1
        return count
    finally:
        book.close()


def load(source, schema, paths):
    loc = schema['localization']
    command = [os.environ.get('HCGF_DOTNET', 'dotnet'), str(bundled_luban())]
    with tempfile.TemporaryDirectory(prefix='hcgf-luban-') as directory:
        stage = Path(directory)
        def run(*args):
            try:
                result = subprocess.run(command + list(args), cwd=stage, capture_output=True,
                                        text=True, timeout=120)
            except subprocess.TimeoutExpired as exc:
                raise ValueError('Luban timed out') from exc
            if args == ('--version',):  # This CLI exits 1 even on a successful version query.
                return (result.stdout + result.stderr).strip()
            if result.returncode:
                raise ValueError('Luban failed: ' + (result.stdout + result.stderr)[-4000:])
            return result.stdout.strip()
        if run('--version') != 'Luban ' + VERSION:
            raise ValueError('Expected Luban ' + VERSION)
        records = {r['name']: r['fields'] for r in schema['records']}
        names = {t['row']: t['name'] for t in schema['tables']}
        data, counts, filenames = {}, {}, {}
        for relative in paths:
            path = source / relative
            dest = stage / relative.relative_to('Luban')
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, dest)
            if relative.parent == EXCEL:
                continue
            row = row_name(path)
            local = path.parent.name == 'Local'
            name = 'L10n' if local else names[row]
            fields = localization_fields(loc) if local else records[row]
            counts[name] = validate_workbook(dest, fields)
            filenames[name] = f'{path.parent.name}_Tb{row}.json'.lower()
        shutil.copyfile(TOOLS.parent / 'luban.conf', stage / 'luban.conf')
        run('--conf', 'luban.conf', '-t', 'all', '-d', 'json', '--strict',
            '-x', 'tableImporter.name=gameframex', '-x', 'outputDataDir=out')
        for name, file in filenames.items():
            data[name] = json.loads((stage / 'out' / file).read_text(encoding='utf-8-sig'))
        for name, count in counts.items():
            if not isinstance(data[name], list) or len(data[name]) != count:
                raise ValueError(f'{name}: expected {count} rows from Luban')
    languages = {}
    translations = data.pop('L10n')
    for row in translations:
        if not row['key'].strip():
            raise ValueError('Empty translation key')
        for b in loc['bindings']:
            entries = languages.setdefault(b['file'], {})
            value = row[b['language']]
            if not value.strip() or row['key'] in entries:
                raise ValueError('Missing or duplicate translation: ' + row['key'])
            entries[row['key']] = value
    if not languages:
        raise ValueError('Missing localization rows')
    return data, languages
