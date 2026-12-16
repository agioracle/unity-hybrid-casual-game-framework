"""Optional Excel adapter. No .NET or spreadsheet package needed for JSON builds."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

VERSION = '5.1.0+4a0f0310d6465f02b77c82e947df2804a6cd4881'


TOOLS = Path(__file__).resolve().parent / 'Tools' / 'Luban'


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


def workbook(source, name):
    if not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*\.xlsx', name):
        raise ValueError(f'Invalid Excel filename: {name}')
    return source / 'Luban' / name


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


def load(source, schema):
    tables = [t for t in schema['tables'] if 'excel' in t]
    loc = schema['localization']
    if not tables and 'excel' not in loc:
        return {}, {}
    for table in tables:
        if (source / table['file']).exists():
            raise ValueError(f"Conflicting JSON and Excel sources for {table['name']}")
    if 'excel' in loc:
        tables.append(dict(name='L10n', row='L10nRow', key='key', excel=loc['excel']))
    names = [t['excel'].lower() for t in tables]
    if len(names) != len(set(names)):
        raise ValueError('Duplicate Excel source')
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
        module = ET.Element('module', name='')
        for name, members in schema.get('enums', {}).items():
            enum = ET.SubElement(module, 'enum', name=name)
            for member, number in members.items():
                ET.SubElement(enum, 'var', name=member, value=str(number))
        records = list(schema['records'])
        if 'excel' in loc:
            records.append(dict(name='L10nRow', fields=localization_fields(loc)))
        for record in records:
            bean = ET.SubElement(module, 'bean', name=record['name'], sep=',')
            for field in record['fields']:
                ET.SubElement(bean, 'var', name=field['name'], type=luban_type(field))
        counts = {}
        field_map = {r['name']: r['fields'] for r in records}
        for t in tables:
            path = workbook(source, t['excel'])
            shutil.copyfile(path, stage / path.name)
            counts[t['name']] = validate_workbook(stage / path.name, field_map[t['row']])
            ET.SubElement(module, 'table', name=t['name'], value=t['row'],
                          input=path.name, index=t['key'])
        ET.ElementTree(module).write(stage / 'schema.xml', encoding='utf-8')
        conf = dict(groups=[dict(names=['all'], default=True)],
                    schemaFiles=[dict(fileName='schema.xml', type='')], dataDir='.',
                    targets=[dict(name='all', manager='Tables', groups=['all'], topModule='cfg')])
        (stage / 'luban.conf').write_text(json.dumps(conf))
        run('--conf', 'luban.conf', '-t', 'all', '-d', 'json', '--strict', '-x', 'outputDataDir=out')
        data = {t['name']: json.loads((stage / 'out' / (t['name'].lower() + '.json')).read_text(encoding='utf-8-sig'))
                for t in tables}
        for name, count in counts.items():
            if not isinstance(data[name], list) or len(data[name]) != count:
                raise ValueError(f'{name}: expected {count} rows from Luban')
    languages = {}
    translations = data.pop('L10n') if 'excel' in loc else []
    for row in translations:
        if not row['key'].strip():
            raise ValueError('Empty translation key')
        for b in loc['bindings']:
            entries = languages.setdefault(b['file'], {})
            value = row[b['language']]
            if not value.strip() or row['key'] in entries:
                raise ValueError('Missing or duplicate translation: ' + row['key'])
            entries[row['key']] = value
    if 'excel' in loc and not languages:
        raise ValueError('Missing localization rows')
    return data, languages
