"""Sprite atlas (§493): search and collect from the public CC0 dataset `Angais/pixel-art-atlas-1.4m` (1.4M native 16x16 sprites with captions)
without downloading it. The captions are indexed locally once (small columns only); we fetch only the sprites a person looks at or keeps.

Everything that fetches sprites from Hugging Face goes through one gate (the queue): a few at a time, and a 429/5xx answer backs off and
retries instead of hammering the server. Fetched sprites are kept on disk
(`local/keep/atlas-cache`, exempt from the daily clean) so a second look costs nothing; a project's own collection lives in
`<project>/assets/atlas/<slug>.png` + `<slug>.json` (caption, subject, source row, licence)."""
from __future__ import annotations

from array import array
import io
import json
import re
import sqlite3
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

from PIL import Image

from .effects import REPO_ROOT
from .trash import Trash

DATASET = "Angais/pixel-art-atlas-1.4m"
SERVER = "https://datasets-server.huggingface.co"
SOURCE = f"https://huggingface.co/datasets/{DATASET}"
LICENCE = "CC0-1.0"
CACHE = REPO_ROOT / "local" / "keep" / "atlas-cache"
MAX_PAGE = 100          # the dataset server's cap per request
RETRIES = 4

_state = threading.Lock()
_waiting = 0
_active = 0
_hits: dict[str, tuple[float, array]] = {}  # recent searches -> every matching row in display order: the table is scanned once per query, not per page
_RESULT_TTL = 600
_HITS_KEPT = 12


def status() -> dict:
    with _state:
        return {"waiting": _waiting, "active": _active}


def _png_path(idx: int) -> Path:
    return CACHE / f"{idx}.png"


# Sprites are NOT fetched one by one (the dataset server's /rows answers 429 after a few dozen calls). They live in the parquet shards in row
# groups of ~2000 sprites (~0.6 MB, one range read, ~2 s); we read the whole group the sprite is in, keep every sprite of it in a local SQLite
# file, and so the neighbours (a prompt's siblings are adjacent rows) and every later look are free. Groups load a few at a time (the queue).
IMAGES = CACHE / "images.sqlite"
GROUP_SLOTS = 3
PIECE = 2037          # rows per parquet row group (about; used to cluster hits)
_gslots = threading.Semaphore(GROUP_SLOTS)
_group_locks: dict[tuple[int, int], threading.Lock] = {}
_meta: dict[int, tuple] = {}          # shard -> (parquet metadata, [first row of each row group])
_bases: list[int] | None = None       # first global row of each shard
_fs = None


def _imgdb() -> sqlite3.Connection:
    CACHE.mkdir(parents=True, exist_ok=True)
    db = sqlite3.connect(IMAGES, timeout=60)
    db.execute("CREATE TABLE IF NOT EXISTS images (idx INTEGER PRIMARY KEY, png BLOB)")
    return db


def _blob(idx: int) -> bytes | None:
    db = _imgdb()
    try:
        r = db.execute("SELECT png FROM images WHERE idx = ?", (idx,)).fetchone()
    finally:
        db.close()
    return r[0] if r else None


def _shard_bases() -> list[int]:
    global _bases
    if _bases is None:
        db = _db()
        rows = [r for _, r in db.execute("SELECT n, rows FROM shards ORDER BY n")]
        db.close()
        if len(rows) < SHARDS:
            raise ValueError("the sprite index is not built yet")
        _bases = [sum(rows[:i]) for i in range(SHARDS)]
    return _bases


def _open_shard(n: int):
    """The parquet file of shard n and its (cached) footer."""
    import pyarrow.parquet as pq
    from huggingface_hub import HfFileSystem
    global _fs
    _fs = _fs or HfFileSystem()
    f = _fs.open(f"datasets/{DATASET}/data/train-{n:03d}.parquet", "rb")
    if n not in _meta:
        md = pq.ParquetFile(f).metadata
        starts, t = [], 0
        for g in range(md.num_row_groups):
            starts.append(t)
            t += md.row_group(g).num_rows
        _meta[n] = (md, starts)
    return f, pq.ParquetFile(f, metadata=_meta[n][0])


def _locate(idx: int) -> tuple[int, int, int]:
    """(shard, row group, global row of that group's first sprite) of a row."""
    import bisect
    bases = _shard_bases()
    n = bisect.bisect_right(bases, idx) - 1
    if n not in _meta:
        _open_shard(n)[0].close()
    starts = _meta[n][1]
    g = bisect.bisect_right(starts, idx - bases[n]) - 1
    return n, g, bases[n] + starts[g]


def _load_group(n: int, g: int, first: int) -> None:
    last = None
    for attempt in range(RETRIES):
        try:
            f, pf = _open_shard(n)
            with f:
                col = pf.read_row_group(g, columns=["image"]).column("image").to_pylist()
            db = _imgdb()
            with db:
                db.executemany("INSERT OR IGNORE INTO images VALUES (?,?)", ((first + i, c["bytes"]) for i, c in enumerate(col)))
            db.close()
            return
        except Exception as e:   # noqa: BLE001 - a hiccup of the network or of the server: wait and try again
            last = e
            time.sleep(min(20.0, 2.0 * 2 ** attempt))
    raise ValueError(f"could not read sprites from Hugging Face: {last}")


def ensure(idx: int) -> None:
    """Make sure the sprite of this row is in the local store; loads its row group through the queue when it is not."""
    global _waiting, _active
    if _blob(idx) is not None:
        return
    n, g, first = _locate(idx)
    with _state:
        _waiting += 1
        lock = _group_locks.setdefault((n, g), threading.Lock())
    try:
        with lock:
            if _blob(idx) is not None:   # another request loaded the group while this one waited
                return
            with _gslots:
                with _state:
                    _active += 1
                try:
                    _load_group(n, g, first)
                finally:
                    with _state:
                        _active -= 1
    finally:
        with _state:
            _waiting -= 1


ROW_SLOTS = 4             # one-sprite requests in flight at once (the fast path)
_row_slots = threading.Semaphore(ROW_SLOTS)
_idx_locks: dict[int, threading.Lock] = {}
_rows_pause_until = 0.0   # after the dataset server says "too many requests" the fast path rests until then and the big pieces do the work


def _get(url: str, timeout: float = 25) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": "pixelpipe-atlas/1"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return r.read()


def _fast(idx: int) -> bytes | None:
    """One sprite on its own through the dataset server (two tiny requests, about 2 s, many at once). None when the server pushes back."""
    global _rows_pause_until, _waiting, _active
    if time.time() < _rows_pause_until:
        return None
    with _state:
        _waiting += 1
    with _row_slots:
        with _state:
            _waiting -= 1
            _active += 1
        try:
            if time.time() < _rows_pause_until:
                return None
            q = urllib.parse.urlencode({"dataset": DATASET, "config": "default", "split": "train", "offset": idx, "length": 1})
            src = json.loads(_get(f"{SERVER}/rows?{q}"))["rows"][0]["row"]["image"]["src"]
            data = _get(src)
            db = _imgdb()
            with db:
                db.execute("INSERT OR IGNORE INTO images VALUES (?,?)", (idx, data))
            db.close()
            return data
        except urllib.error.HTTPError as e:
            if e.code == 429:
                wait = e.headers.get("Retry-After")
                _rows_pause_until = time.time() + min(120.0, float(wait) if wait and wait.isdigit() else 15.0)
            return None
        except (urllib.error.URLError, TimeoutError, OSError, ValueError, KeyError, IndexError):
            return None
        finally:
            with _state:
                _active -= 1


def sprite_bytes(idx: int) -> bytes:
    """The PNG of one row: from the local store; else on its own (fast); else by loading the ~2000-sprite piece it sits in (slower, never
    rate limited)."""
    legacy = _png_path(idx)
    if legacy.is_file():
        return legacy.read_bytes()
    data = _blob(idx)
    if data is None:
        with _idx_locks.setdefault(idx, threading.Lock()):   # a prefetch and the browser asking for the same sprite fetch it once
            data = _blob(idx) or _fast(idx)
            if data is None:
                ensure(idx)
                data = _blob(idx)
    if data is None:
        raise ValueError(f"sprite {idx} not found")
    return data


_prefetcher = None


_pending: set[int] = set()


def prefetch(idxs: list[int]) -> None:
    """Start fetching these sprites in the background, in order, so a page's pictures are on their way before the browser asks for them."""
    from concurrent.futures import ThreadPoolExecutor
    global _prefetcher
    _prefetcher = _prefetcher or ThreadPoolExecutor(ROW_SLOTS + GROUP_SLOTS, thread_name_prefix="atlas-prefetch")
    for i in idxs:
        with _state:
            if i in _pending:
                continue
            _pending.add(i)
        _prefetcher.submit(_job, i)


def _job(i: int) -> None:
    try:
        _quiet(sprite_bytes, i)
    finally:
        with _state:
            _pending.discard(i)


def ready(idx: int) -> bytes | None:
    """The sprite if it is already here; otherwise None, and it is fetched in the background (the browser asks again a moment later, so no
    request of the browser sits waiting on a slow download and blocks the others)."""
    legacy = _png_path(idx)
    data = legacy.read_bytes() if legacy.is_file() else _blob(idx)
    if data is None:
        prefetch([idx])
    return data


def _quiet(fn, *a) -> None:
    try:
        fn(*a)
    except Exception:   # noqa: BLE001 - the browser's own request will report the error
        pass


# --- the caption index ------------------------------------------------------------------------------------------------------------
# Hugging Face's own search endpoint takes 5 to 75 seconds on a dataset this size, so we do not use it. Instead the three small columns
# (caption, subject; ~5 MB per shard, read by byte range, never the images) of the 15 parquet shards are copied once into a local SQLite
# file (~70 MB) and searched there in a fraction of a second. Sprites themselves are still fetched one at a time, on demand.
SHARDS = 15
INDEX = CACHE / "index.sqlite"
_index_lock = threading.Lock()
_index_state = {"state": "none", "done": 0, "error": None}


def _db() -> sqlite3.Connection:
    CACHE.mkdir(parents=True, exist_ok=True)
    db = sqlite3.connect(INDEX, timeout=60)
    db.execute("CREATE TABLE IF NOT EXISTS sprites (idx INTEGER PRIMARY KEY, caption TEXT, subject TEXT)")
    db.execute("CREATE TABLE IF NOT EXISTS shards (n INTEGER PRIMARY KEY, rows INTEGER)")
    return db


def index_status() -> dict:
    with _index_lock:
        if _index_state["state"] == "none":
            try:
                done = _db().execute("SELECT COUNT(*) FROM shards").fetchone()[0] if INDEX.is_file() else 0
            except sqlite3.Error:
                done = 0
            if done >= SHARDS:
                _index_state.update(state="ready", done=done)
            elif done:
                _index_state["done"] = done
        return dict(_index_state, total=SHARDS)


def _build_index() -> None:
    try:
        import pyarrow.parquet as pq
        from huggingface_hub import HfFileSystem
        fs = HfFileSystem()
        db = _db()
        done = {n: rows for n, rows in db.execute("SELECT n, rows FROM shards")}
        offset = 0
        for n in range(SHARDS):
            if n in done:
                offset += done[n]
                continue
            with fs.open(f"datasets/{DATASET}/data/train-{n:03d}.parquet", "rb") as f:
                tb = pq.ParquetFile(f).read(columns=["caption", "subject"])
            caps, subs = tb.column("caption").to_pylist(), tb.column("subject").to_pylist()
            with db:
                db.executemany("INSERT OR REPLACE INTO sprites VALUES (?,?,?)", ((offset + i, c, s) for i, (c, s) in enumerate(zip(caps, subs))))
                db.execute("INSERT OR REPLACE INTO shards VALUES (?,?)", (n, len(caps)))
            offset += len(caps)
            with _index_lock:
                _index_state["done"] = n + 1
        with _index_lock:
            _index_state.update(state="ready", done=SHARDS, error=None)
    except Exception as e:   # noqa: BLE001 - the page shows the reason and can start again
        with _index_lock:
            _index_state.update(state="failed", error=f"{e.__class__.__name__}: {e}")


def start_index() -> dict:
    """Start building the caption index in the background (once); a second call while it runs, or after it is ready, does nothing."""
    st = index_status()
    if st["state"] in ("building", "ready"):
        return st
    with _index_lock:
        _index_state.update(state="building", error=None)
    threading.Thread(target=_build_index, name="pixelpipe-atlas-index", daemon=True).start()
    return index_status()


def search(query: str, offset: int = 0, length: int = 48) -> dict:
    """One page of hits for a text query: `{total, items: [{idx, caption, subject}]}`. Every word must appear in the caption or the subject;
    an exact subject comes first, then rows in dataset order (siblings of one prompt sit together, so fewer pieces to load)."""
    words = re.findall(r"[a-z0-9']+", (query or "").lower())
    if not words:
        raise ValueError("type something to search for")
    st = index_status()
    if st["state"] != "ready":
        raise ValueError(f"the sprite index is still being built ({st['done']}/{SHARDS}); try again in a minute")
    length = max(1, min(int(length), MAX_PAGE))
    offset = max(0, int(offset))
    phrase = " ".join(words)
    hit = _hits.get(phrase)
    db = _db()
    try:
        if hit and time.time() - hit[0] < _RESULT_TTL:
            ids = hit[1]
        else:
            where = " AND ".join("(caption LIKE ? OR subject LIKE ?)" for _ in words)
            args = [x for w in words for x in (f"%{w}%", f"%{w}%")]
            # Within the same relevance, hits that sit in the same ~2000-row piece of the dataset come first: one piece is one download, so a
            # page of hits from a few dense pieces arrives several times faster than the same number scattered over the whole dataset.
            sql = (f"SELECT idx FROM (SELECT idx, caption, subject, COUNT(*) OVER (PARTITION BY idx / {PIECE}) AS dense "
                   f"FROM sprites WHERE {where}) ORDER BY (subject = ?) DESC, (caption = ?) DESC, dense DESC, idx")
            ids = array("q", (r[0] for r in db.execute(sql, [*args, phrase, phrase])))
            _hits[phrase] = (time.time(), ids)
            for k in sorted(_hits, key=lambda k: _hits[k][0])[:-_HITS_KEPT]:
                _hits.pop(k, None)
        page = list(ids[offset:offset + length])
        marks = ",".join("?" * len(page))
        got = {i: (c, sub) for i, c, sub in db.execute(f"SELECT idx, caption, subject FROM sprites WHERE idx IN ({marks})", page)} if page else {}
    finally:
        db.close()
    items = [{"idx": i, "caption": got[i][0], "subject": got[i][1]} for i in page if i in got]
    prefetch(page)   # the sprites load as the page asks for them (img/{idx}), through the queue
    return {"total": len(ids), "items": items}


def scaled(png: Path, scale: int) -> bytes:
    """A sprite enlarged by a whole number with nearest-neighbour, for download."""
    im = Image.open(png).convert("RGBA")
    scale = max(1, min(int(scale), 64))
    if scale > 1:
        im = im.resize((im.width * scale, im.height * scale), Image.NEAREST)
    buf = io.BytesIO()
    im.save(buf, format="PNG")
    return buf.getvalue()


class Collection:
    """A project's collected sprites: `<project>/assets/atlas/<slug>.png` + `<slug>.json`."""

    def __init__(self, root: Path):
        self.dir = root / "assets" / "atlas"
        self.trash = Trash(root, None)

    def _slug(self, caption: str, idx: int) -> str:
        base = re.sub(r"[^a-z0-9]+", "-", caption.lower()).strip("-")[:40] or "sprite"
        return f"{base}-{idx}"

    def collect(self, idx: int, caption: str, subject: str, tag: str = "", group: str = "") -> dict:
        slug = self._slug(caption, idx)
        png = self.dir / f"{slug}.png"
        if png.is_file():
            return self._item(slug)
        data = sprite_bytes(idx)
        self.dir.mkdir(parents=True, exist_ok=True)
        png.write_bytes(data)
        meta = {"idx": idx, "caption": caption, "subject": subject, "tag": tag, "group": group, "licence": LICENCE, "source": SOURCE, "at": time.time()}
        (self.dir / f"{slug}.json").write_text(json.dumps(meta, ensure_ascii=False), encoding="utf-8")
        return self._item(slug)

    def _item(self, slug: str) -> dict:
        try:
            meta = json.loads((self.dir / f"{slug}.json").read_text(encoding="utf-8"))
        except (OSError, ValueError):
            meta = {}
        return {"slug": slug, "idx": meta.get("idx"), "caption": meta.get("caption", slug), "subject": meta.get("subject", ""), "tag": meta.get("tag", ""), "group": meta.get("group", ""), "at": meta.get("at", 0),
                "licence": meta.get("licence", LICENCE)}

    def list(self) -> list[dict]:
        if not self.dir.is_dir():
            return []
        return sorted((self._item(p.stem) for p in self.dir.glob("*.png")), key=lambda i: -i["at"])

    def file(self, slug: str) -> Path:
        f = self.dir / f"{Path(slug).name}.png"
        if not f.is_file():
            raise KeyError(f"no such sprite: {slug}")
        return f

    def remove(self, slug: str) -> None:
        f = self.file(slug)
        self.trash.discard("atlas", f"图集精灵 {slug}", paths=[f, self.dir / f"{f.stem}.json"], meta={"slug": slug})

    def pack(self, scale: int = 1) -> bytes:
        items = self.list()
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
            for it in items:
                z.writestr(f"{it['slug']}.png", scaled(self.file(it["slug"]), scale))
            z.writestr("manifest.json", json.dumps({"source": SOURCE, "licence": LICENCE, "scale": scale, "sprites": items}, ensure_ascii=False, indent=2))
        return buf.getvalue()
