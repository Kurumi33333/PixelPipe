"""The effect library (handbook §481): pixelfx's 244 code-made pixel effects, browsed, recoloured and adopted into a project.

Two halves. The *catalog* is the upstream `patch-gg/pixelfx` checkout (default `local/keep/pixelfx`, env `PIXELPIPE_FX`), read through
`scripts/fx_catalog.mjs`; sprite sheets are rendered on demand by its own `tools/render.mjs` into a cache and never stored in git.
The *library* is what a project adopted: one folder per effect under `<project>/assets/effects/<slug>/` holding the sheet png and a
`<slug>.pixelpipe.json` manifest in the same shape as a character clip's, plus the options it was made with, so it can be re-made.

A missing checkout or node is a plain "not available", never an exception at import time.
"""
from __future__ import annotations

import hashlib
import io
import json
import logging
import os
import re
import shutil
import subprocess
import threading
import time
import zipfile
from datetime import datetime, timezone
from pathlib import Path
from tempfile import NamedTemporaryFile

from PIL import Image

from .config import REPO_ROOT
from .trash import Trash

FX_REPO = Path(os.environ.get("PIXELPIPE_FX") or REPO_ROOT / "local" / "keep" / "pixelfx")
CACHE = REPO_ROOT / "local" / "keep" / "fx-cache"   # rendered sheets; `local/keep` is exempt from the daily clean
_CATALOG_SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "fx_catalog.mjs"
_POSTER_SCRIPT = _CATALOG_SCRIPT.with_name("fx_poster.mjs")
_HEX = re.compile(r"^#[0-9a-fA-F]{3,8}$")
_NODE_LOCK = threading.BoundedSemaphore(3)   # at most three node renders at once
_THUMB_LOCK = threading.Lock()   # one big sheet is held in memory at a time while a preview is cut
CUSTOM = "custom"   # the checkout folder where projects' own effects are mirrored (effects_custom.py)
_catalog: dict | None = None
_catalog_lock = threading.Lock()
UPDATE_INTERVAL = 24 * 60 * 60
_log = logging.getLogger(__name__)


def node() -> str | None:
    return shutil.which("node")


def available() -> bool:
    return (FX_REPO / "tools" / "render.mjs").is_file() and node() is not None


def _git(*args: str, timeout: int = 10) -> str:
    result = subprocess.run(
        ["git", "-C", str(FX_REPO), *args], check=True, capture_output=True,
        text=True, encoding="utf-8", errors="replace", timeout=timeout,
        env={**os.environ, "GIT_TERMINAL_PROMPT": "0"},
    )
    return result.stdout.strip()


def _read_catalog() -> dict:
    if not available():
        raise KeyError(f"the pixelfx checkout or node is missing ({FX_REPO})")
    out = subprocess.run([node(), str(_CATALOG_SCRIPT), str(FX_REPO)], check=True, capture_output=True, timeout=120)
    data = json.loads(out.stdout.decode("utf-8"))
    if (FX_REPO / ".git").exists():
        try:
            data["revision"] = int(_git("rev-parse", "--short=12", "HEAD")[:12], 16)
        except (OSError, subprocess.SubprocessError):
            data["revision"] = 0
    return data


def catalog() -> dict:
    """Read from the local checkout and cache until a successful update."""
    global _catalog
    with _catalog_lock:
        if _catalog is None:
            _catalog = _read_catalog()
        return _catalog


def check_upstream() -> None:
    """At most once a day, fast-forward to the configured upstream while preserving local edits."""
    global _catalog
    if not available() or not (FX_REPO / ".git").exists():
        return
    repo_key = hashlib.sha256(os.fsencode(FX_REPO.resolve())).hexdigest()[:16]
    marker = CACHE / f"pixelfx-checked-{repo_key}"
    try:
        if marker.exists() and time.time() - marker.stat().st_mtime < UPDATE_INTERVAL:
            return
        marker.parent.mkdir(parents=True, exist_ok=True)
        marker.touch()
        branch = _git("symbolic-ref", "--short", "HEAD")
        remote = _git("config", "--get", f"branch.{branch}.remote")
        if remote == ".":
            return
        _git("fetch", "--no-tags", remote, timeout=45)
        with _catalog_lock:
            current = _git("rev-parse", "HEAD")
            upstream = _git("rev-parse", "@{upstream}")
            if current == upstream:
                return
            _git("merge", "--ff-only", "--no-autostash", "--no-overwrite-ignore", upstream)
            if _git("rev-parse", "HEAD") != current:
                _catalog = _read_catalog()
                _log.info("PixelFX catalog updated to %s", upstream[:12])
    except subprocess.CalledProcessError as exc:
        _log.warning("PixelFX automatic update skipped: %s", exc.stderr.strip() if exc.stderr else exc)
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as exc:
        _log.warning("PixelFX automatic update skipped: %s", exc)


def _effect(fx_id: str) -> dict:
    if fx_id.startswith(CUSTOM + "/"):   # a project's own effect: its meta comes from its source file
        from . import effects_custom

        return effects_custom.meta_of(fx_id)
    for e in catalog()["effects"]:
        if e["id"] == fx_id:
            return e
    raise KeyError(f"no such effect: {fx_id}")


def clean_options(opts: dict | None) -> dict:
    """The few options the library exposes, checked: palette (hex ramp), seed, flip, light. Anything else is dropped."""
    o = dict(opts or {})
    out: dict = {}
    pal = o.get("palette")
    if pal is not None:
        if not (isinstance(pal, list) and 3 <= len(pal) <= 12 and all(isinstance(c, str) and _HEX.match(c) for c in pal)):
            raise ValueError("palette must be 3–12 hex colours")
        out["palette"] = pal
    if o.get("seed") is not None:
        out["seed"] = int(o["seed"])
        if not 0 <= out["seed"] <= 99999:
            raise ValueError("seed must be 0–99999")
    if o.get("flip"):
        out["flip"] = True
    if o.get("light") is not None:
        out["light"] = round(float(o["light"]), 2)
        if not 0 <= out["light"] <= 3:
            raise ValueError("light must be 0–3")
    return out


def _key(opts: dict) -> str:
    return "default" if not opts else hashlib.sha1(json.dumps(opts, sort_keys=True).encode()).hexdigest()[:10]


def _render_cache(fx_id: str) -> Path:
    if fx_id.startswith(CUSTOM + "/"):
        return CACHE
    revision = catalog().get("revision", 0)
    return CACHE / f"stock-{revision}" if revision else CACHE


def _render(ids: list[str], opts: dict, out: Path) -> None:
    cmd = [node(), str(FX_REPO / "tools" / "render.mjs"), *ids, "--sheet", "--no-actor", "--out", str(out)]
    if "seed" in opts:
        cmd += ["--seed", str(opts["seed"])]
    extra = {k: v for k, v in opts.items() if k != "seed"}
    if extra:
        cmd += ["--opts", json.dumps(extra)]
    with _NODE_LOCK:
        subprocess.run(cmd, check=True, capture_output=True, timeout=180, cwd=FX_REPO)


def sheet(fx_id: str, opts: dict | None = None) -> tuple[Path, Path]:
    """(png, json) of the effect's sprite sheet with these options, rendered once and cached."""
    _effect(fx_id)   # unknown id -> KeyError, and nothing odd ever reaches the command line
    o = clean_options(opts)
    root = _render_cache(fx_id) / _key(o)
    name = fx_id.split("/")[1]
    png, js = root / fx_id / f"{name}.png", root / fx_id / f"{name}.json"
    if not (png.is_file() and js.is_file()):
        try:
            _render([fx_id], o, root)
        except subprocess.CalledProcessError as e:
            raise ValueError(f"render failed: {e.stderr.decode('utf-8', 'replace')[-300:]}") from e
    if not js.is_file():
        raise KeyError(f"no sheet for {fx_id}")
    return png, js


THUMB_FRAMES = 1000   # every frame is kept (a lower frame rate looked bad); only the empty margin is cropped away


THUMB_SMALL = 200    # the longer side of a grid card's frame, px: a card is never bigger than this, so more pixels are only memory


def thumb(fx_id: str, small: bool = False) -> tuple[Path, dict]:
    """A light preview of the default sheet for the grid: every frame cropped to the part of the picture
    that ever has anything in it (so a tiny spark is drawn big, not lost in a 356 x 244 stage). Some sheets are 20 MB; this is a few KB.
    Returns (png, {cell, frames, fps, cols, peak}); frames laid out cols to a row, cached beside the sheets."""
    if small:
        return _thumb_small(fx_id)
    png, js = sheet(fx_id, {})
    name = fx_id.split("/")[1]
    d = png.parents[3] / "thumb" / fx_id
    out, meta_f = d / f"{name}.png", d / f"{name}.json"
    if out.is_file() and meta_f.is_file():
        m = json.loads(meta_f.read_text(encoding="utf-8"))
        if m.get("v") == 3:
            return out, m
    sheet_meta = json.loads(js.read_text(encoding="utf-8"))
    fr = sheet_meta["frames"]
    n, px = len(fr), sheet_meta["meta"]["pixelfx"]
    k = min(n, THUMB_FRAMES)
    pick = [round(i * (n - 1) / (k - 1)) for i in range(k)] if k > 1 else [0]
    fw, fh = px["frameSize"]
    with _THUMB_LOCK, Image.open(png) as im:
        im = im.convert("RGBA")
        boxes = [(fr[i]["frame"]["x"], fr[i]["frame"]["y"]) for i in pick]
        crops = [im.crop((x, y, x + fw, y + fh)) for x, y in boxes]
    fill = [sum(c.getchannel("A").histogram()[1:]) for c in crops]
    union = None
    for c in crops:
        b = c.getchannel("A").getbbox()
        if b:
            union = b if union is None else (min(union[0], b[0]), min(union[1], b[1]), max(union[2], b[2]), max(union[3], b[3]))
    union = union or (0, 0, fw, fh)
    x0, y0, x1, y1 = max(0, union[0] - 2), max(0, union[1] - 2), min(fw, union[2] + 2), min(fh, union[3] + 2)
    cw, ch = x1 - x0, y1 - y0
    cols = max(1, min(k, 4096 // cw))   # a long effect wraps into rows: one 70,000 px wide strip would be too wide for a browser to hold
    strip = Image.new("RGBA", (cw * cols, ch * -(-k // cols)))
    for i, c in enumerate(crops):
        strip.paste(c.crop((x0, y0, x1, y1)), ((i % cols) * cw, (i // cols) * ch))
    d.mkdir(parents=True, exist_ok=True)
    tmp = d / f"{name}.png.tmp"
    strip.save(tmp, format="PNG", optimize=True)
    os.replace(tmp, out)
    meta = {"cell": [cw, ch], "frames": k, "fps": round(px["fps"] * k / n, 3), "loop": bool(px["loop"]),
            "peak": fill.index(max(fill)), "cols": cols, "v": 3}   # the fullest frame: a card starts there, so a burst is not shown empty
    meta_f.write_text(json.dumps(meta), encoding="utf-8")
    return out, meta


def _thumb_small(fx_id: str) -> tuple[Path, dict]:
    """The same preview with every frame shrunk to the size of a grid card (same frames, same speed; the card smoothed it down anyway). The full one of a
    big effect is a 4000 x 9000 picture, 140 MB once decoded; a page of those is what made the grid drop frames and eat memory (§518)."""
    png, m = thumb(fx_id)
    cw, ch = m["cell"]
    if max(cw, ch) <= THUMB_SMALL:
        return png, m
    f = THUMB_SMALL / max(cw, ch)
    name = fx_id.split("/")[1]
    out, meta_f = png.with_name(f"{name}.s.png"), png.with_name(f"{name}.s.json")
    stamp = png.stat().st_mtime_ns
    if out.is_file() and meta_f.is_file():
        sm = json.loads(meta_f.read_text(encoding="utf-8"))
        if sm.get("v") == 3 and sm.get("src") == stamp and sm.get("side") == THUMB_SMALL:
            return out, sm
    sw, sh, k, cols0 = max(1, round(cw * f)), max(1, round(ch * f)), m["frames"], m["cols"]
    cols = max(1, min(k, 4096 // sw))
    with _THUMB_LOCK, Image.open(png) as im:
        im = im.convert("RGBa")   # premultiplied, so averaging does not pull dark edges out of transparent pixels
        strip = Image.new("RGBa", (sw * cols, sh * -(-k // cols)))
        for i in range(k):
            x, y = (i % cols0) * cw, (i // cols0) * ch
            strip.paste(im.crop((x, y, x + cw, y + ch)).resize((sw, sh), Image.BOX), ((i % cols) * sw, (i // cols) * sh))
    tmp = out.with_name(f"{name}.s.png.tmp")
    strip.convert("RGBA").save(tmp, format="PNG")
    os.replace(tmp, out)
    sm = dict(m, cell=[sw, sh], cols=cols, src=stamp, side=THUMB_SMALL)
    meta_f.write_text(json.dumps(sm), encoding="utf-8")
    return out, sm


def preview_module(module: str) -> Path:
    """Expose stock ES modules and their relative imports to the workbench origin."""
    module = re.sub(r"^\d{1,15}/", "", module)
    valid = re.fullmatch(r"(?:core/[a-z0-9_-]+|fx/(?:[a-z0-9_-]+/)?[a-z0-9_-]+)\.js", module)
    if not valid or module.startswith(f"fx/{CUSTOM}/") or module == "fx/index.js":
        raise KeyError("unknown preview module")
    root = (FX_REPO / "src").resolve()
    path = root / module
    if path.resolve() != path or not path.is_file():
        raise KeyError("unknown preview module")
    return path


def preview_poster(fx_id: str) -> Path:
    """Render and cache a single stock preview frame, with no sheet generation."""
    source = preview_module(f"fx/{fx_id}.js")
    _effect(fx_id)
    stamp = source.stat().st_mtime_ns
    out = _render_cache(fx_id) / "poster" / fx_id / f"preview-{stamp}.png"
    if not out.is_file():
        with _NODE_LOCK:
            if out.is_file():
                return out
            result = subprocess.run(
                [node(), str(_POSTER_SCRIPT), str(FX_REPO), fx_id],
                check=True, capture_output=True, timeout=30,
            )
        out.parent.mkdir(parents=True, exist_ok=True)
        # Concurrent requests can render the same poster. Publish only complete files.
        handle = NamedTemporaryFile(dir=out.parent, suffix=".tmp", delete=False)
        temporary = Path(handle.name)
        try:
            with handle:
                handle.write(result.stdout)
            os.replace(temporary, out)
        finally:
            temporary.unlink(missing_ok=True)
    return out


def sheet_info(fx_id: str, opts: dict | None = None) -> dict:
    _, js = sheet(fx_id, opts)
    m = json.loads(js.read_text(encoding="utf-8"))["meta"]
    return {"frames": m["pixelfx"]["frames"], "cell": m["pixelfx"]["frameSize"], "columns": m["pixelfx"]["columns"],
            "fps": m["pixelfx"]["fps"], "loop": m["pixelfx"]["loop"], "pivot": m["pixelfx"]["pivot"]}


# --- the project's library ------------------------------------------------------------------------------------------
def _now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def _slug(text: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "_", text.lower()).strip("_")
    return s or "effect"


class Library:
    """One project's adopted effects. `root` is the project folder; `ppu` is the project's pixels per unit."""

    def __init__(self, root: Path, ppu: int):
        self.dir = root / "assets" / "effects"
        self.trash = Trash(root, None)
        self.ppu = ppu

    def _manifest(self, slug: str) -> Path:
        return self.dir / slug / f"{slug}.pixelpipe.json"

    def list(self) -> list[dict]:
        out = []
        for m in sorted(self.dir.glob("*/*.pixelpipe.json")) if self.dir.is_dir() else []:
            try:
                d = json.loads(m.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                continue
            d["rev"] = int(m.stat().st_mtime)
            out.append(d)
        return out

    def favorites(self) -> list[str]:
        f = self.dir / "favorites.json"
        return json.loads(f.read_text(encoding="utf-8")) if f.is_file() else []

    def set_favorite(self, fx_id: str, on: bool) -> list[str]:
        _effect(fx_id)
        favs = [x for x in self.favorites() if x != fx_id] + ([fx_id] if on else [])
        self.dir.mkdir(parents=True, exist_ok=True)
        (self.dir / "favorites.json").write_text(json.dumps(favs, ensure_ascii=False), encoding="utf-8")
        return favs

    def adopt(self, fx_id: str, opts: dict | None, scale: int = 1, name: str | None = None, slug: str | None = None) -> dict:
        """Take the effect with these options into the library. `slug` re-makes an existing entry; otherwise a free name is chosen
        (walk the id's own name, then -2, -3 ...). `scale` is a whole-number nearest-neighbour enlargement, because the effects are
        drawn for a 24 x 38 px figure and ours stand 64 to 90 px high."""
        if not 1 <= scale <= 4:
            raise ValueError("scale must be 1–4")
        eff = _effect(fx_id)
        o = clean_options(opts)
        png, js = sheet(fx_id, o)
        meta = json.loads(js.read_text(encoding="utf-8"))
        px = meta["meta"]["pixelfx"]
        if slug is None:
            base = _slug(name or eff["name"])
            slug, n = base, 2
            while self._manifest(slug).exists():
                slug, n = f"{base}-{n}", n + 1
        elif not self._manifest(slug).exists():
            raise KeyError(f"not in the library: {slug}")
        (self.dir / slug).mkdir(parents=True, exist_ok=True)
        with Image.open(png) as im:
            im = im.convert("RGBA")
            if scale > 1:
                im = im.resize((im.width * scale, im.height * scale), Image.NEAREST)
            tmp = self.dir / slug / f"{slug}.png.tmp"
            im.save(tmp, format="PNG")
            os.replace(tmp, self.dir / slug / f"{slug}.png")
        cw, ch = px["frameSize"][0] * scale, px["frameSize"][1] * scale
        ox, oy = px["pivot"][0] * scale, px["pivot"][1] * scale
        manifest = {
            "pixelpipe_version": 1, "kind": "effect", "effect": fx_id, "name": name or (self.get(slug) or {}).get("name") or eff["name"],
            "clip": slug, "texture": f"{slug}.png", "cell": [cw, ch], "ppu": self.ppu,
            "pivot": [round(ox / cw, 4), round(1 - oy / ch, 4)], "loop": px["loop"], "fps": px["fps"], "scale": scale,
            "options": o, "rect_origin": "top-left", "category": eff["category"], "adopted_at": _now(),
            "frames": [{"name": f"{slug}_{i:02d}", "rect": [f["frame"]["x"] * scale, f["frame"]["y"] * scale, cw, ch], "duration_ms": f["duration"]}
                       for i, f in enumerate(meta["frames"])],
        }
        self._manifest(slug).write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
        manifest["rev"] = int(self._manifest(slug).stat().st_mtime)
        return manifest

    def get(self, slug: str) -> dict | None:
        m = self._manifest(slug)
        return json.loads(m.read_text(encoding="utf-8")) if m.is_file() else None

    def rename(self, slug: str, name: str) -> dict:
        d = self.get(slug)
        if d is None:
            raise KeyError(f"not in the library: {slug}")
        d["name"] = name.strip() or d["name"]
        self._manifest(slug).write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding="utf-8")
        return d

    def remove(self, slug: str) -> None:
        d = (self.dir / slug).resolve()
        if self.dir.resolve() not in d.parents or not d.is_dir():
            raise KeyError(f"not in the library: {slug}")
        self.trash.discard("effect_render", f"特效库 {slug}", paths=[d], meta={"slug": slug})

    def image(self, slug: str) -> Path:
        p = (self.dir / slug / f"{slug}.png").resolve()
        if self.dir.resolve() not in p.parents or not p.is_file():
            raise KeyError(f"not in the library: {slug}")
        return p

    def pack(self, project: str) -> bytes:
        """Every adopted effect as one zip: <slug>/<slug>.png + <slug>.pixelpipe.json, and pack.json listing them."""
        items = self.list()
        if not items:
            raise KeyError("no effects adopted yet")
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
            for d in items:
                s = d["clip"]
                z.write(self.dir / s / f"{s}.png", f"{s}/{s}.png")
                z.writestr(f"{s}/{s}.pixelpipe.json", json.dumps({k: v for k, v in d.items() if k != "rev"}, ensure_ascii=False, indent=2))
            z.writestr("pack.json", json.dumps({"project": project, "kind": "effects", "exported_at": _now(), "ppu": self.ppu,
                                               "effects": [{"clip": d["clip"], "name": d["name"], "effect": d["effect"]} for d in items]}, ensure_ascii=False, indent=2))
        return buf.getvalue()
