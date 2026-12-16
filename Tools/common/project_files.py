"""File-level transactions for project initialization and profile refresh."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import tempfile


def sha(file):
    if not file.is_file():
        return None
    digest = hashlib.sha256()
    with file.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def checked(root, name):
    rel = Path(name)
    if rel.is_absolute() or '..' in rel.parts or not rel.parts:
        raise ValueError('Invalid project path: ' + str(name))
    path = root / rel
    if path.resolve() != path or path.is_symlink():
        raise ValueError('Refusing linked project path: ' + str(name))
    return path


def inventory(root, names):
    result = {}
    for name in names:
        base = checked(root, name)
        for file in base.rglob('*') if base.is_dir() else [base]:
            if file.is_symlink():
                raise ValueError('Linked source: ' + str(file))
            if file.is_file() and '__pycache__' not in file.parts and file.name != '.DS_Store':
                result[file.relative_to(root).as_posix()] = sha(file)
    return result


def atomic_copy(src, dest):
    dest.parent.mkdir(exist_ok=True, parents=True)
    with tempfile.NamedTemporaryFile(dir=dest.parent, prefix='.hcgf-', delete=False) as f:
        temp = Path(f.name)
    try:
        shutil.copyfile(src, temp)
        shutil.copymode(src, temp)
        os.replace(temp, dest)
    finally:
        temp.unlink(missing_ok=True)


def restore(root, transaction):
    journal = transaction / 'journal.json'
    rows = json.loads(journal.read_text())
    for name, before, after in reversed(rows):
        path = checked(root, name)
        if sha(path) == before:
            continue
        if sha(path) != after:
            raise ValueError('File changed outside transaction: ' + name)
        if before is None:
            path.unlink()
        else:
            saved = checked(transaction / 'before', name)
            if sha(saved) != before:
                raise ValueError('Invalid backup: ' + name)
            atomic_copy(saved, path)
    journal.rename(transaction / 'rolled-back.json')


def commit(root, stage, transaction, changes, marker):
    """Publish the marker last. Keep original bytes for explicit interrupted-run recovery."""
    rows = []
    transaction.mkdir(parents=True)
    for name in sorted(changes, key=lambda key: (key == marker, key)):
        path = checked(root, name)
        before = changes[name]
        if sha(path) != before or path.is_dir():
            raise ValueError('Target changed: ' + name)
        if before is not None:
            atomic_copy(path, transaction / 'before' / name)
        rows.append((name, before, sha(checked(stage, name))))
    journal = transaction / 'journal.json'
    pending = transaction / 'preparing.json'
    pending.write_text(json.dumps(rows, indent=2))
    pending.rename(journal)
    try:
        for name, before, after in rows:
            path = checked(root, name)
            if sha(path) != before:
                raise ValueError('Target changed during commit: ' + name)
            if after is None:
                path.unlink()
                for folder in path.parents:
                    if folder == root or any(folder.iterdir()):
                        break
                    folder.rmdir()
            else:
                atomic_copy(stage / name, path)
        journal.rename(transaction / 'committed.json')
    except BaseException:
        restore(root, transaction)
        raise
