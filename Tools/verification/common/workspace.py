"""Create isolated Unity inputs independently of persistent verification evidence."""
from contextlib import contextmanager
from pathlib import Path
import shutil
import tempfile

from verification.common.unity import ROOT


@contextmanager
def workspace(keep=False):
    if keep:
        directory = Path(tempfile.mkdtemp(prefix='hcgf-')).resolve()
        print('Retained workspace:', directory, flush=True)
        yield directory
    else:
        with tempfile.TemporaryDirectory(prefix='hcgf-') as tmp:
            yield Path(tmp).resolve()


def copy_cache(project, source=ROOT):
    cache = source / 'Library/PackageCache'
    destination = project / 'Library/PackageCache'
    if cache.is_dir() and not cache.is_symlink() and not destination.exists():
        shutil.copytree(cache, destination, ignore=shutil.ignore_patterns('com.hcgf.*'))
