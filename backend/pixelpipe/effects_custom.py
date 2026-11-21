"""A project's own pixel effects (handbook §487), next to the stock pixelfx ones.

Their source of truth is `<project>/assets/effects-src/<slug>.js` (an ordinary pixelfx effect module, so Codex can write one there
directly) plus `<slug>.json` ({name, from}). An effect imports the library by relative path, so before any render the sources are
mirrored into the checkout's `src/fx/custom/` folder as `<project>--<slug>.js`; their ids are `custom/<project>--<slug>`.
The stock effects are never touched and cannot be deleted; only these can be created, edited, renamed and removed.
"""
from __future__ import annotations

import json
import re
import shutil
import subprocess
import threading
import time
from pathlib import Path

from . import effects as fx
from .trash import Trash

CUSTOM = fx.CUSTOM
_SLUG = re.compile(r"[a-z0-9][a-z0-9_-]*")
_cache: dict[str, tuple[str, dict]] = {}
_LOCK = threading.Lock()   # several candidates are written at once: they must not pick the same slug
STATUSES = ('candidate', 'adopted', 'rejected')

BLANK = """import { fit, TAU } from "../../core/index.js";

// A new effect. `draw(p, t, o)` paints one frame: p is the painter, t the time in seconds (0 .. meta.duration), o the options.
// Coordinates are pixels from `meta.origin`; y grows downward. Try p.disc / p.dot / p.glow / p.line, then press Save.
export const meta = {
  name: "New effect",
  desc: "A pulsing orb with sparks.",
  tags: ["custom"],
  size: [64, 64],
  origin: [32, 32],
  duration: 1.2,
  loop: true,
  fps: 30,
  bg: "dark",
  options: { palette: ["#1a1030", "#3a1c70", "#6a34b8", "#9a5cf0", "#c48cff", "#e6c4ff", "#ffffff"], seed: 1 },
};

export function draw(p, t, o) {
  const C = fit(o.palette, 7), ph = t / meta.duration;
  p.glow(0, 0, 16 + 3 * Math.sin(ph * TAU), C[3], 0.5);
  p.disc(0, 0, 6 + Math.sin(ph * TAU), C[4], 1);
  p.disc(0, 0, 3, C[6], 1);
  for (let i = 0; i < 6; i++) {
    const a = (i / 6 + ph) * TAU, d = 12 + 3 * Math.sin(ph * TAU * 2 + i);
    p.dot(Math.cos(a) * d, Math.sin(a) * d, i % 2 ? C[5] : C[4], 1);
  }
}
"""


def mirror_dir() -> Path:
    return fx.FX_REPO / "src" / "fx" / CUSTOM


def pid_of(fx_id: str) -> str:
    return fx_id.split("/")[1].split("--")[0]


def meta_of(fx_id: str) -> dict:
    """Meta of one custom effect, read from the already-mirrored file."""
    for e in _read(pid_of(fx_id))["effects"]:
        if e["id"] == fx_id:
            return e
    raise KeyError(f"no such effect: {fx_id}")


def _read(pid: str) -> dict:
    """{effects, broken} of this project's custom effects (cached until one mirrored file changes)."""
    d = mirror_dir()
    files = sorted(d.glob(f"{pid}--*.js")) if d.is_dir() else []
    sig = repr([(f.name, f.stat().st_mtime_ns) for f in files])
    hit = _cache.get(pid)
    if hit and hit[0] == sig:
        return hit[1]
    if not files:
        data: dict = {"effects": [], "broken": []}
    else:
        if not fx.available():
            raise KeyError(f"the pixelfx checkout or node is missing ({fx.FX_REPO})")
        out = subprocess.run([fx.node(), str(fx._CATALOG_SCRIPT), str(fx.FX_REPO), CUSTOM], check=True, capture_output=True, timeout=120)
        full = json.loads(out.stdout.decode("utf-8"))
        pre = f"{CUSTOM}/{pid}--"
        data = {"effects": [e for e in full["effects"] if e["id"].startswith(pre)],
                "broken": [b for b in full["broken"] if b["id"].startswith(pre)]}
    _cache[pid] = (sig, data)
    return data


def forget(fx_id: str) -> None:
    """Drop everything rendered for this id (its source changed or it is gone)."""
    if fx.CACHE.is_dir():
        for d in fx.CACHE.iterdir():
            if d.is_dir():
                shutil.rmtree(d / fx_id, ignore_errors=True)


class Custom:
    """One project's own effects. `root` is the project folder."""

    def __init__(self, root: Path, pid: str):
        self.dir = root / "assets" / "effects-src"
        self.pid = pid
        self.trash = Trash(root, None)

    def _js(self, slug: str) -> Path:
        return self.dir / f"{slug}.js"

    def _side(self, slug: str) -> Path:
        return self.dir / f"{slug}.json"

    def _check(self, slug: str) -> str:
        if not _SLUG.fullmatch(slug) or "--" in slug or not self._js(slug).is_file():
            raise KeyError(f"no such custom effect: {slug}")
        return slug

    def id(self, slug: str) -> str:
        return f"{CUSTOM}/{self.pid}--{slug}"

    def sync(self) -> None:
        """Mirror this project's sources into the checkout (only what differs); drop mirrors whose source is gone."""
        dst = mirror_dir()
        dst.mkdir(parents=True, exist_ok=True)
        keep = set()
        for f in sorted(self.dir.glob("*.js")) if self.dir.is_dir() else []:
            if not _SLUG.fullmatch(f.stem) or "--" in f.stem:
                continue
            t = dst / f"{self.pid}--{f.stem}.js"
            keep.add(t.name)
            data = f.read_bytes()
            if not t.is_file() or t.read_bytes() != data:
                t.write_bytes(data)
        for t in dst.glob(f"{self.pid}--*.js"):
            if t.name not in keep:
                t.unlink()

    def _side_data(self, slug: str) -> dict:
        try:
            return json.loads(self._side(slug).read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return {}

    def list(self) -> dict:
        self.sync()
        data = _read(self.pid)
        pre = f"{CUSTOM}/{self.pid}--"
        items = []
        for e in data["effects"]:
            slug = e["id"][len(pre):]
            side = self._side_data(slug)
            items.append({**e, "slug": slug, "name": side.get("name") or e["name"], "base": side.get("from"),
                          "category": side.get("category") or e["category"], "prompt": side.get("prompt"), "change": side.get("change"),
                          "status": side.get("status") or "candidate", "at": side.get("at") or 0, "custom": True,
                          "parent": side["from"][len(pre):] if (side.get("from") or "").startswith(pre) else None})
        return {"items": items, "broken": [{"slug": b["id"][len(pre):], "error": b["error"]} for b in data["broken"]]}

    def _get(self, slug: str) -> dict:
        data = self.list()
        for it in data["items"]:
            if it["slug"] == slug:
                return it
        raise ValueError(next((b["error"] for b in data["broken"] if b["slug"] == slug), "it does not load"))

    def source(self, slug: str) -> str:
        return self._js(self._check(slug)).read_text(encoding="utf-8")

    def create(self, name: str, base: str | None = None, code: str | None = None, category: str | None = None,
               tags: list[str] | None = None, prompt: str | None = None, origin: str | None = None, change: str | None = None) -> dict:
        """A new effect: the given source (a generated one, with its category), a copy of a stock (or another custom) effect, or the blank template."""
        name = (name or "").strip() or "New effect"
        if code is not None:
            pass
        elif base:
            e = fx._effect(base)
            if base.startswith(CUSTOM + "/"):
                code = (mirror_dir() / f"{base.split('/')[1]}.js").read_text(encoding="utf-8")
            else:   # `./_lib.js` and friends were relative to the stock folder; the copy lives in `custom/`
                code = (fx.FX_REPO / "src" / "fx" / f"{base}.js").read_text(encoding="utf-8")
                code = re.sub(r'(from\s+")\./', lambda m: f'{m.group(1)}../{e["category"]}/', code)
        else:
            code = BLANK
        self.dir.mkdir(parents=True, exist_ok=True)
        stem = fx._slug(name).replace("_", "-") or "effect"
        side = {"name": name, "from": origin or base, "status": "candidate", "at": time.time()}
        if change:
            side["change"] = change
        if category:
            side["category"] = category
        if prompt:
            side["prompt"] = prompt
        with _LOCK:
            slug, n = stem, 2
            while self._js(slug).exists():
                slug, n = f"{stem}-{n}", n + 1
            self._js(slug).write_text(code, encoding="utf-8")
            self._side(slug).write_text(json.dumps(side, ensure_ascii=False), encoding="utf-8")
        try:
            return self._get(slug)
        except ValueError:
            self.trash.scrap(self._js(slug), "the source that was just written does not load: the half-made effect is dropped")
            self.trash.scrap(self._side(slug), "its side file, same half-made effect")
            forget(self.id(slug))
            self.sync()
            raise

    def save(self, slug: str, code: str | None = None, name: str | None = None, category: str | None = None,
             tags: list[str] | None = None, status: str | None = None) -> dict:
        """Save the source and/or the name/category/status. A source that does not load is refused and the old one stays."""
        self._check(slug)
        if status is not None and status not in STATUSES:
            raise ValueError(f"status must be one of {STATUSES}")
        if name is not None or category is not None or status is not None:
            side = self._side_data(slug)
            if name is not None:
                side["name"] = name.strip() or side.get("name") or slug
            if category:
                side["category"] = category
            if status:
                side["status"] = status
            self._side(slug).write_text(json.dumps(side, ensure_ascii=False), encoding="utf-8")
        if code is not None:
            old = self._js(slug).read_text(encoding="utf-8")
            if code != old:
                self._js(slug).write_text(code, encoding="utf-8")
                try:
                    it = self._get(slug)
                except ValueError:
                    self._js(slug).write_text(old, encoding="utf-8")
                    self.sync()
                    raise
                forget(self.id(slug))
                return it
        return self._get(slug)

    def remove(self, slug: str) -> None:
        self._check(slug)
        self.trash.discard("effect", f"特效 {slug}", paths=[self._js(slug), self._side(slug)], meta={"slug": slug})
        forget(self.id(slug))
        self.sync()

    def purge(self) -> list[str]:
        """Delete every rejected effect for good."""
        gone = [it["slug"] for it in self.list()["items"] if it["status"] == "rejected"]
        for slug in gone:
            self.remove(slug)
        return gone
