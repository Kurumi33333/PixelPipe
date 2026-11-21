"""Guard for the recycle bin (handbook §576): user work is deleted ONLY through `pixelpipe/trash.py`.

If this test failed for you, you wrote a raw delete (`shutil.rmtree`, `.unlink(`, `os.remove(`, `.rmdir(`, `DELETE FROM`) in
`backend/pixelpipe/`. Do not add it to BASELINE. Decide what you are deleting:

* the user's work (a character, sheet, candidate, asset, effect, library item, document ...)
      -> `self.trash.discard(kind, label, paths=[...], tables=[(table, where, args), ...])` on the Workbench (`wb(pid).trash`)
         The user then sees it in the recycle bin, can restore it, and only `Trash.purge/empty` really erases it.
* something disposable (temp file, cache, staging folder, half-written output)
      -> `self.trash.scrap(path, "why this is disposable")`

BASELINE lists the older call sites that still delete directly (staging/transaction machinery, regenerable output). It may only
shrink: when you migrate one, lower its number; when it reaches 0, remove the line.
"""
import re
from pathlib import Path

SRC = Path(__file__).resolve().parents[1] / "pixelpipe"
RAW = re.compile(r"shutil\.rmtree|\.unlink\(|os\.remove\(|os\.unlink\(|\.rmdir\(|DELETE FROM")
EXEMPT = {"trash.py"}   # the one module that is allowed to delete

BASELINE = {
    "effects.py": 1,         # a temp file of a render
    "effects_custom.py": 2,  # the render cache and the synced copies of the sources: regenerable
    "generation.py": 1,
    "wb_character.py": 1,    # the roster link rows of a deleted character (a link, not user work)
    # Existing operations moved out of workbench.py (41) and wb_roster.py (3).
    "wb_candidates.py": 4,
    "wb_conversion.py": 1,
    "wb_file_transaction.py": 3,
    "wb_files.py": 10,
    "wb_library.py": 17,
    "wb_normalize.py": 2,
    "wb_playtest.py": 3,
    "wb_references.py": 1,
    "wb_roster_apply.py": 2,
    "wb_world.py": 1,
}


def _counts() -> dict[str, int]:
    out = {}
    for f in sorted(SRC.rglob("*.py")):
        if f.name in EXEMPT:
            continue
        n = sum(1 for line in f.read_text(encoding="utf-8").splitlines() if RAW.search(line) and not line.lstrip().startswith("#"))
        if n:
            out[f.relative_to(SRC).as_posix()] = n
    return out


def test_no_new_raw_deletes_outside_trash_py():
    found = _counts()
    grown = {f: (n, BASELINE.get(f, 0)) for f, n in found.items() if n > BASELINE.get(f, 0)}
    assert not grown, (
        "raw delete added outside pixelpipe/trash.py (file: now, allowed). Route it through Workbench.trash.discard() "
        "(user work: recoverable) or .scrap(path, why) (disposable). See the docstring of tests/test_no_raw_delete.py and "
        f"handbook §576.\n{grown}")


def test_baseline_only_shrinks():
    found = _counts()
    stale = {f: (found.get(f, 0), n) for f, n in BASELINE.items() if found.get(f, 0) < n}
    assert not stale, f"lower BASELINE (file: now, baseline) since these were migrated:\n{stale}"
