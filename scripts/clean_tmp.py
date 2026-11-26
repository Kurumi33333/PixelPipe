"""Remove task scratch outputs under local/ after three days without modifications.

    python scripts/clean_tmp.py --dry
    python scripts/clean_tmp.py --days 3

Each top-level task folder is one cleanup unit. Tools, backups and reusable caches
in local/bin, local/backup and local/keep are retained. Project databases and
session state under projects/<id>/local are outside the cleanup scope.
"""
import argparse
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
KEEP = {"bin", "backup", "keep", ".gitkeep"}


def safe_target(path: Path) -> bool:
    base = ROOT / "local"
    if base.is_symlink() or base.is_junction() or not base.resolve().is_relative_to(ROOT.resolve()):
        raise ValueError("local/ must be a directory inside the workspace")
    return (path.name not in KEEP and not path.is_symlink() and not path.is_junction()
            and path.resolve().parent == base.resolve())


def newest_mtime(path: Path) -> float:
    try:
        modified = path.stat().st_mtime
        if path.is_dir():
            for child in path.rglob("*"):
                if child.is_symlink() or child.is_junction():
                    continue
                try:
                    modified = max(modified, child.stat().st_mtime)
                except OSError:
                    pass
        return modified
    except OSError:
        return time.time()


def size_of(path: Path) -> int:
    try:
        if path.is_file():
            return path.stat().st_size
        return sum(child.stat().st_size for child in path.rglob("*")
                   if child.is_file() and not child.is_symlink())
    except OSError:
        return 0


def candidates():
    base = ROOT / "local"
    if base.is_dir():
        for entry in base.iterdir():
            if safe_target(entry):
                yield entry


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--days", type=float, default=3)
    parser.add_argument("--dry", action="store_true")
    args = parser.parse_args()
    if not args.days > 0:
        parser.error("--days must be greater than zero")
    cutoff = time.time() - args.days * 86400
    total = count = failed = 0
    for entry in sorted(candidates()):
        if newest_mtime(entry) >= cutoff:
            continue
        size = size_of(entry)
        if args.dry:
            print(f"{size / 1e6:9.1f} MB  {entry.relative_to(ROOT)}")
        else:
            try:
                if not safe_target(entry):
                    raise ValueError("cleanup target changed or left local/")
                shutil.rmtree(entry) if entry.is_dir() else entry.unlink()
            except (OSError, ValueError) as error:
                print(f"could not remove {entry}: {error}", file=sys.stderr)
                failed += 1
                continue
        total += size
        count += 1
    print(f"{'would remove' if args.dry else 'removed'} {count} entries, {total / 1e9:.2f} GB (older than {args.days:g} days)")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
