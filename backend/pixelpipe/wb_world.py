"""Project world documents, extracted text and the embedded asset catalogue."""
from __future__ import annotations

from pathlib import Path

from . import worlddocs


class WorldMixin:
    # --- world (§25 ②) ---------------------------------------------------------------------------
    def get_world(self) -> dict:
        path = self.p.world_path
        docs = []
        for f in sorted(self.p.world_dir.glob("*")) if self.p.world_dir.exists() else []:
            if f.is_file():
                t = self.p.world_dir / ".text" / (f.name + ".txt")
                docs.append({"name": f.name, "size": f.stat().st_size, "chars": len(t.read_text(encoding="utf-8")) if t.exists() else 0,
                             "editable": worlddocs.is_editable(f.name), "mtime": f.stat().st_mtime})
        return {"text": path.read_text(encoding="utf-8") if path.exists() else "", "docs": docs,
                "updated_at": path.stat().st_mtime if path.exists() else None}

    @staticmethod
    def _doc_name(name: str) -> str:
        import re

        base = re.sub(r'[\\/:*?"<>|\x00-\x1f]+', "_", name.replace("\\", "/").rsplit("/", 1)[-1]).strip(". ")
        if not base:
            raise ValueError("file name is empty")
        return base

    def world_add_doc(self, name: str, data: bytes) -> dict:
        """Keep the original file and its extracted text; both feed the Agent as world context. Only editable text formats are
        taken, because roster changes are written back into the documents (§43)."""
        from .doctext import extract_text

        name = self._doc_name(name)
        if not worlddocs.is_editable(name):
            raise ValueError("only editable documents can be uploaded (md, markdown, txt, html, htm): roster changes are written back into them; "
                             "convert a pdf or word file to one of these first")
        if len(data) > 30 * 1024 * 1024:
            raise ValueError("file is larger than 30 MB")
        worlddocs.decode(data)
        text = extract_text(name, data)
        (self.p.world_dir / ".text").mkdir(parents=True, exist_ok=True)
        (self.p.world_dir / name).write_bytes(data)
        (self.p.world_dir / ".text" / (name + ".txt")).write_text(text, encoding="utf-8")
        return self.get_world()

    def world_delete_doc(self, name: str) -> dict:
        name = self._doc_name(name)
        for f in (self.p.world_dir / name, self.p.world_dir / ".text" / (name + ".txt")):
            f.unlink(missing_ok=True)
        return self.get_world()

    def set_world(self, text: str) -> dict:
        self.p.world_path.write_text(text, encoding="utf-8")
        return self.get_world()

    def _world(self) -> str:
        """Everything the Agent should know about the world: the written text plus every uploaded document."""
        parts = [self.get_world()["text"].strip()]
        tdir = self.p.world_dir / ".text"
        for f in sorted(tdir.glob("*.txt")) if tdir.exists() else []:
            parts.append(f"## {f.name[:-4]}\n{f.read_text(encoding='utf-8')}")
        return "\n\n".join(p for p in parts if p)

    def _doc_files(self) -> list[Path]:
        d = self.p.world_dir
        return [f for f in sorted(d.glob("*")) if f.is_file() and worlddocs.is_editable(f.name)] if d.exists() else []

    def _reindex(self, name: str, data: bytes) -> None:
        from .doctext import extract_text

        path = self.p.world_dir / ".text" / (name + ".txt")
        writer = getattr(self, "_write_project_file", None)
        if writer:
            writer(path, extract_text(name, data).encode("utf-8"))
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(extract_text(name, data), encoding="utf-8")

    def _doc_state(self) -> dict[str, dict]:
        """Every editable document as it is now: its bytes, decoded text, slim view and the embedded parts behind the tokens."""
        out = {}
        for name, raw in {f.name: f.read_bytes() for f in self._doc_files()}.items():
            text, fmt = worlddocs.decode(raw)
            slim, keep = worlddocs.slim(text)
            out[name] = {"raw": raw, "text": text, "fmt": fmt, "slim": slim, "keep": keep}
        return out

    def _doc_prose(self) -> dict[str, str]:
        """Each editable document's extracted text: the index the Agent and the search read."""
        from .doctext import extract_text

        out = {}
        for f in self._doc_files():
            t = self.p.world_dir / ".text" / (f.name + ".txt")
            out[f.name] = t.read_text(encoding="utf-8") if t.exists() else extract_text(f.name, f.read_bytes())
        return out

    def _agent_docs(self) -> dict[str, str]:
        """The editable documents as the Agent may edit them: slim, catalogue emptied, embedded images as tokens (§43)."""
        return {n: worlddocs.strip_catalog(s["slim"]) for n, s in self._doc_state().items()}

    def _catalog(self) -> str:
        rows = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
        for name, doc in self._doc_state().items():
            if worlddocs.CATALOG_START not in doc["slim"] and worlddocs.CATALOG_END not in doc["slim"]:
                continue
            legacy, races = worlddocs.parse_catalog(name, doc["slim"])
            merged = {r["id"]: r for r in legacy}
            merged.update({r["id"]: r for r in rows})
            legacy_ids = [r["id"] for r in legacy]
            order = legacy_ids + [r["id"] for r in rows if r["id"] not in set(legacy_ids)]
            return worlddocs.catalog_markdown_with_races([merged[rid] for rid in order], races)
        return worlddocs.catalog_markdown(rows)

    def _docs_untouched(self, ch: dict) -> bool:
        """The documents an applied proposal wrote are still exactly what it wrote (not re-uploaded or deleted since)."""
        for d in ch.get("applied_docs") or ch.get("docs") or []:
            f = self.p.world_dir / d["name"]
            if not f.exists():
                return False
            raw = f.read_bytes()
            if "sha_after" in d:
                if worlddocs.sha(raw) != d["sha_after"]:
                    return False
            elif worlddocs.slim(worlddocs.decode(raw)[0])[0] != d["after"]:
                return False
        return True

    def character_doc_refs(self, cid: str) -> list[dict]:
        """The paragraphs of the world documents that name this character, for the character card's 「文档段落」 (§280)."""
        self.character(cid)
        names = {r["name"] for r in self.db.all("SELECT name FROM roster WHERE character_id = ? OR id = ?", cid, cid)}
        names |= {(self.db.one("SELECT name FROM characters WHERE id = ?", cid) or {}).get("name") or ""}
        names.discard("")
        out = []
        for doc, text in self._doc_prose().items():
            for i, line in enumerate(text.split("\n"), 1):
                s = line.strip()
                if s and any(n in s for n in names):
                    out.append({"doc": doc, "excerpt": s[:240], "line": i})
        return out
