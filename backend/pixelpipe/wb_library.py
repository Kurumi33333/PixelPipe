"""Asset library backups, clear and restart recovery."""
from __future__ import annotations

import json
import os
import shutil
import sqlite3
import uuid
import zipfile
from datetime import datetime, timezone
from pathlib import Path

from . import worlddocs
from .store import now
from .wb_errors import CharacterBusy
from .wb_files import _atomic_write_bytes, _recovery_path
from .wb_jobs import (
    _active_character_jobs,
    _job_guard,
)


class LibraryMixin:
    def _library_backup_dir(self, create: bool = False) -> Path:
        backups_root = self.p.root / "backups"
        if backups_root.is_symlink():
            raise OSError(f"备份目录不能是符号链接：{backups_root}")
        bdir = backups_root / "library"
        if create:
            bdir.mkdir(parents=True, exist_ok=True)
        if bdir.is_symlink() or (bdir.exists() and not bdir.is_dir()):
            raise OSError(f"资产库备份目录不是普通文件夹：{bdir}")
        return bdir

    def _recover_library_clear_stages(self) -> None:
        """Finish committed cleanups or roll back staged files after an interrupted clear."""
        bdir = self._library_backup_dir()
        if not bdir.exists():
            return

        conn = self.db.conn()
        for stage in sorted(bdir.glob(".*.staging")):
            if stage.is_symlink() or not stage.is_dir():
                raise OSError(f"资产清理暂存路径不是普通文件夹：{stage}")
            operation = stage.name[1:-len(".staging")]
            if not operation or not all(c in "0123456789abcdef" for c in operation.lower()):
                continue
            record = self.db.one("SELECT staging_path, backup_path FROM library_clear_ops WHERE id = ?", operation)
            if record:
                expected = stage.relative_to(self.p.root).as_posix()
                if record["staging_path"] != expected:
                    raise OSError(f"资产清理恢复记录与暂存目录不一致：{stage}")
                try:
                    shutil.rmtree(stage)
                except OSError:
                    continue  # the database commit is complete; retry leftover cleanup next start
                with conn:
                    conn.execute("DELETE FROM library_clear_ops WHERE id = ?", (operation,))
                continue

            manifest_path = stage / "manifest.json"
            if not manifest_path.is_file():
                leftovers = list(stage.iterdir())
                # The manifest is atomically published before any source directory is moved.
                if leftovers and all(
                    item.name.startswith(".manifest.json.") and item.name.endswith(".tmp") and item.is_file()
                    for item in leftovers
                ):
                    for item in leftovers:
                        item.unlink()
                    leftovers = []
                if leftovers:
                    raise OSError(f"资产清理暂存目录缺少恢复清单，请保留并检查：{stage}")
                stage.rmdir()
                continue
            try:
                manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError) as error:
                raise OSError(f"资产清理恢复清单无法读取，请保留暂存目录：{stage}") from error

            backup = _recovery_path(self.p.root, manifest.get("backup"))
            if not backup.is_file():
                raise OSError(f"资产清理备份缺失，无法自动恢复，请保留暂存目录：{stage}")

            for relative in manifest.get("directories", []):
                source = _recovery_path(self.p.root, relative)
                staged = stage / Path(relative)
                if staged.exists() or staged.is_symlink():
                    if staged.is_symlink() or not staged.is_dir():
                        raise OSError(f"资产清理暂存项不是普通文件夹，请保留：{staged}")
                    if source.exists() or source.is_symlink():
                        raise OSError(f"恢复时原目录与暂存目录同时存在，请保留两处数据：{source}、{staged}")
                    source.parent.mkdir(parents=True, exist_ok=True)
                    os.replace(staged, source)

            with zipfile.ZipFile(backup) as archive:
                for item in manifest.get("documents", []):
                    for key in ("path", "index_path"):
                        relative = item.get(key)
                        if not relative:
                            continue
                        target = _recovery_path(self.p.root, relative)
                        member = item.get("doc_archive" if key == "path" else "index_archive")
                        if key == "index_path" and not item.get("had_index"):
                            target.unlink(missing_ok=True)
                            continue
                        if not member:
                            raise OSError(f"恢复清单缺少文档备份索引：{relative}")
                        _atomic_write_bytes(target, archive.read(member), operation)
            shutil.rmtree(stage)

        # A process may stop after deleting the stage but before deleting its committed marker.
        for record in self.db.all("SELECT id, staging_path FROM library_clear_ops"):
            stage = _recovery_path(self.p.root, record["staging_path"])
            if not stage.exists():
                with conn:
                    conn.execute("DELETE FROM library_clear_ops WHERE id = ?", (record["id"],))

    # --- clear the library (§49) -----------------------------------------------------------
    LIBRARY_TABLES = ("assets", "candidates", "generations", "sheets", "specs", "characters")   # children first (foreign keys)

    def library_counts(self) -> dict:
        n = {t: self.db.one(f"SELECT COUNT(*) n FROM {t}")["n"] for t in (*self.LIBRARY_TABLES, "roster", "roster_proposals")}
        with _job_guard:
            active = sum(sum(counts.values()) for (pid, _), counts in _active_character_jobs.items() if pid == self.p.id)
        n["busy"] = (self.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]
                     + self.db.one("SELECT COUNT(*) n FROM sheets WHERE status IN ('queued','running')")["n"] + active)
        return n

    def _protected_library_backup_paths(self) -> set[str]:
        """Return archives still needed by a staged clear, removing markers whose stage was already cleaned."""
        conn = self.db.conn()
        protected = set()
        for row in self.db.all("SELECT id, staging_path, backup_path FROM library_clear_ops"):
            stage = _recovery_path(self.p.root, row["staging_path"])
            if not stage.exists() and not stage.is_symlink():
                with conn:
                    conn.execute("DELETE FROM library_clear_ops WHERE id = ?", (row["id"],))
            else:
                protected.add(row["backup_path"])
        return protected

    def library_backups(self) -> list[dict]:
        """List only completed library archives and mark any still tied to recovery metadata."""
        with _job_guard:
            bdir = self._library_backup_dir()
            if not bdir.exists():
                return []
            protected = self._protected_library_backup_paths()
            rows = []
            for path in bdir.iterdir():
                if path.name.startswith(".") or path.suffix.lower() != ".zip" or path.is_symlink() or not path.is_file():
                    continue
                try:
                    stat = path.stat()
                except FileNotFoundError:
                    continue
                relative = path.relative_to(self.p.root).as_posix()
                rows.append({
                    "id": path.name,
                    "size_bytes": stat.st_size,
                    "modified_at": datetime.fromtimestamp(stat.st_mtime, timezone.utc).isoformat(timespec="seconds"),
                    "includes_roster": "_roster_" in path.stem or path.stem.endswith("_roster"),
                    "protected": relative in protected,
                })
            return sorted(rows, key=lambda row: row["modified_at"], reverse=True)

    def delete_library_backup(self, backup_id: str) -> dict:
        """Remove one selected library archive, but never one a staged clear still needs to recover."""
        with _job_guard:
            if (not backup_id or backup_id.startswith(".") or Path(backup_id).name != backup_id
                    or "/" in backup_id or "\\" in backup_id or Path(backup_id).suffix.lower() != ".zip"):
                raise ValueError("备份文件名无效")
            bdir = self._library_backup_dir()
            path = bdir / backup_id
            if path.is_symlink():
                raise ValueError("不允许删除符号链接备份")
            if not path.is_file():
                raise KeyError(f"找不到资产库备份：{backup_id}")
            relative = path.relative_to(self.p.root).as_posix()
            if relative in self._protected_library_backup_paths():
                raise CharacterBusy("这份备份仍用于清理恢复，暂时不能删除")
            path.unlink()
            return {"deleted": backup_id}

    def clear_library(self, roster: bool = False) -> dict:
        """Back up, stage, and clear the generated library as one recoverable operation.

        The database backup and project files are written to a temporary archive first. Live directories are then moved into a
        same-volume staging folder while an IMMEDIATE SQLite transaction removes their rows. Any error before commit restores
        both the directories and changed catalogue documents. The archive remains as the manual recovery point. Project config,
        world prose, concept art, guides, and Unity exports stay in place.
        """
        with _job_guard:
            return self._clear_library_locked(roster)

    def _library_document_changes(self, roster: bool, roster_count: int) -> tuple[dict, list[dict]]:
        # The catalogue is generated from the roster. Clear that block while preserving document prose and embedded assets.
        if roster:
            world_dir = self.p.world_dir
            if world_dir.is_symlink():
                raise ValueError(f"世界观目录不能是符号链接：{world_dir}")
            text_dir = world_dir / ".text"
            if text_dir.is_symlink():
                raise ValueError(f"世界观索引目录不能是符号链接：{text_dir}")
            for document in self._doc_files():
                index = text_dir / f"{document.name}.txt"
                if document.is_symlink() or index.is_symlink():
                    unsafe = document if document.is_symlink() else index
                    raise ValueError(f"世界观文档或索引不能是符号链接：{unsafe}")
        state = self._doc_state() if roster else {}
        doc_changes: list[dict] = []
        if state:
            texts = {name: item["text"] for name, item in state.items()}
            main = worlddocs.primary(list(state), texts)
            has_catalog = any(worlddocs.CATALOG_START in item["slim"] for item in state.values())
            if roster_count or has_catalog:
                from .doctext import extract_text

                for name, item in state.items():
                    if name != main and worlddocs.CATALOG_START not in item["slim"]:
                        continue
                    after = worlddocs.splice_catalog(name, worlddocs.strip_catalog(item["slim"]), [], preserve_existing=False)
                    if after == item["slim"]:
                        continue
                    data = worlddocs.encode(worlddocs.unslim(after, item["keep"]), item["fmt"])
                    index = self.p.world_dir / ".text" / f"{name}.txt"
                    doc_changes.append({
                        "name": name,
                        "path": self.p.world_dir / name,
                        "raw": item["raw"],
                        "index_path": index,
                        "index": index.read_bytes() if index.is_file() else None,
                        "data": data,
                        "index_data": extract_text(name, data).encode("utf-8"),
                    })
        return state, doc_changes

    def _write_library_archive(self, conn: sqlite3.Connection, db_copy: Path, backup_tmp: Path, archive_roots: list[Path]) -> int:
        files = 0
        dst = sqlite3.connect(db_copy)
        try:
            conn.backup(dst)
        finally:
            dst.close()

        with zipfile.ZipFile(backup_tmp, "w", zipfile.ZIP_STORED) as z:  # PNGs are already compressed
            z.write(db_copy, "local/pixelpipe.db")
            for root in archive_roots:
                if root.is_symlink() or not root.is_dir():
                    raise ValueError(f"项目目录不是普通文件夹，无法安全清理：{root}")
                for current, names, filenames in os.walk(root, topdown=True, followlinks=False):
                    names.sort()
                    filenames.sort()
                    folder = Path(current)
                    for name in names:
                        if (folder / name).is_symlink():
                            raise ValueError(f"目录中有符号链接，无法安全清理：{folder / name}")
                    for name in filenames:
                        file = folder / name
                        if file.is_symlink():
                            raise ValueError(f"目录中有符号链接，无法安全清理：{file}")
                        z.write(file, file.relative_to(self.p.root).as_posix())
                        files += 1

        with zipfile.ZipFile(backup_tmp) as z:
            damaged = z.testzip()
            if damaged:
                raise OSError(f"备份校验失败：{damaged}")
        return files

    @staticmethod
    def _restore_library_files(operation: str, changed_docs: list[dict], moved: list[tuple[Path, Path]]) -> list[str]:
        rollback_errors = []
        for change in reversed(changed_docs):
            try:
                _atomic_write_bytes(change["path"], change["raw"], operation)
                if change["index"] is None:
                    change["index_path"].unlink(missing_ok=True)
                else:
                    _atomic_write_bytes(change["index_path"], change["index"], operation)
            except OSError as restore_error:
                rollback_errors.append(str(restore_error))
        for source, target in reversed(moved):
            try:
                source.parent.mkdir(parents=True, exist_ok=True)
                if source.exists():
                    raise OSError(f"原目录已重新出现：{source}")
                os.replace(target, source)
            except OSError as restore_error:
                rollback_errors.append(str(restore_error))
        return rollback_errors

    def _clear_library_locked(self, roster: bool) -> dict:
        conn = self.db.conn()
        before_version = int(conn.execute("PRAGMA data_version").fetchone()[0])
        before = self.library_counts()
        if before["busy"]:
            raise CharacterBusy("还有生成任务在排队或进行中，等它们结束再清空")

        roots = [self.p.approved_dir, self.p.characters_dir, self.p.runs_dir, self.p.root / "videos"]
        archive_roots = [p for p in roots if p.exists() or p.is_symlink()]
        if roster and (self.p.world_dir.exists() or self.p.world_dir.is_symlink()):
            archive_roots.append(self.p.world_dir)

        state, doc_changes = self._library_document_changes(roster, before["roster"])

        operation = uuid.uuid4().hex
        stamp = now().replace(":", "").replace("-", "").replace("+00:00", "Z").replace(".", "")
        bdir = self._library_backup_dir(create=True)
        backup = bdir / f"{stamp}_{'roster_' if roster else ''}{operation[:8]}.zip"
        backup_tmp = bdir / f".{operation}.zip.tmp"
        db_copy = bdir / f".{operation}.sqlite"
        stage_root = bdir / f".{operation}.staging"
        if any(path.exists() or path.is_symlink() for path in (backup, backup_tmp, db_copy, stage_root)):
            raise FileExistsError("资产库备份临时文件冲突，请重试")
        moved: list[tuple[Path, Path]] = []
        changed_docs: list[dict] = []
        backup_ready = False
        files = 0

        def result(cleanup_pending: bool) -> dict:
            removed = {table: before[table] for table in self.LIBRARY_TABLES}
            if roster:
                removed.update(roster=before["roster"], roster_proposals=before["roster_proposals"])
            response = {
                "backup": str(backup),
                "files": files,
                "removed": removed,
                "updated_docs": len(doc_changes),
                "cleanup_pending": cleanup_pending,
            }
            if cleanup_pending:
                response["staging"] = str(stage_root)
            return response

        try:
            files = self._write_library_archive(conn, db_copy, backup_tmp, archive_roots)

            conn.execute("BEGIN IMMEDIATE")
            if int(conn.execute("PRAGMA data_version").fetchone()[0]) != before_version:
                raise CharacterBusy("资产库刚有其他改动，请刷新后重试清空")
            if self.library_counts()["busy"]:
                raise CharacterBusy("还有生成任务在排队或进行中，等它们结束再清空")

            if roster:
                current = self._doc_state()
                if set(current) != set(state) or any(current[name]["raw"] != state[name]["raw"] for name in state):
                    raise CharacterBusy("世界观文档刚有改动，请刷新后重试清空")

            os.replace(backup_tmp, backup)
            backup_ready = True
            stage_root.mkdir()
            for source in roots:
                if not source.exists() and not source.is_symlink():
                    continue
                if source.is_symlink() or not source.is_dir():
                    raise ValueError(f"项目目录不是普通文件夹，无法安全清理：{source}")
                if source.stat().st_dev != stage_root.stat().st_dev:
                    raise OSError(f"资产目录与暂存目录不在同一磁盘，无法保证原子移动：{source}")

            manifest_docs = [{
                "path": change["path"].relative_to(self.p.root).as_posix(),
                "index_path": change["index_path"].relative_to(self.p.root).as_posix(),
                "doc_archive": change["path"].relative_to(self.p.root).as_posix(),
                "index_archive": change["index_path"].relative_to(self.p.root).as_posix(),
                "had_index": change["index"] is not None,
            } for change in doc_changes]
            manifest = {
                "backup": backup.relative_to(self.p.root).as_posix(),
                "directories": [source.relative_to(self.p.root).as_posix() for source in roots],
                "documents": manifest_docs,
            }
            _atomic_write_bytes(stage_root / "manifest.json", json.dumps(manifest, ensure_ascii=False).encode("utf-8"), operation)
            conn.execute(
                "INSERT INTO library_clear_ops(id, staging_path, backup_path, created_at) VALUES (?, ?, ?, ?)",
                (operation, stage_root.relative_to(self.p.root).as_posix(), backup.relative_to(self.p.root).as_posix(), now()),
            )
            for source in roots:
                if not source.exists() and not source.is_symlink():
                    continue
                if source.is_symlink() or not source.is_dir():
                    raise ValueError(f"项目目录不是普通文件夹，无法安全清理：{source}")
                if source.stat().st_dev != stage_root.stat().st_dev:
                    raise OSError(f"资产目录与暂存目录不在同一磁盘，无法保证原子移动：{source}")
                target = stage_root / source.relative_to(self.p.root)
                target.parent.mkdir(parents=True, exist_ok=True)
                os.replace(source, target)
                moved.append((source, target))

            for change in doc_changes:
                changed_docs.append(change)
                _atomic_write_bytes(change["path"], change["data"], operation)
                _atomic_write_bytes(change["index_path"], change["index_data"], operation)

            for table in self.LIBRARY_TABLES:
                conn.execute(f"DELETE FROM {table}")
            conn.execute("DELETE FROM batch_production")
            if roster:
                conn.execute("DELETE FROM roster_proposals")
                conn.execute("DELETE FROM roster")
            else:
                conn.execute("UPDATE roster SET character_id = NULL")
            conn.commit()
        except Exception as error:
            committed = False
            if not conn.in_transaction:
                try:
                    committed = conn.execute("SELECT 1 FROM library_clear_ops WHERE id = ?", (operation,)).fetchone() is not None
                except sqlite3.Error as state_error:
                    raise OSError(f"清空状态暂时无法确认，请保留暂存目录 {stage_root} 和备份 {backup}。") from state_error
            if committed:
                # A commit error can be reported after SQLite has finished the transaction. The marker is the source of truth.
                return result(True)
            if conn.in_transaction:
                conn.rollback()
            rollback_errors = self._restore_library_files(operation, changed_docs, moved)
            if not rollback_errors:
                shutil.rmtree(stage_root, ignore_errors=True)
            detail = f"清空失败，已恢复原数据。{error}"
            if rollback_errors:
                detail = (f"清空失败，自动恢复未完成；请保留暂存目录 {stage_root} 和备份 {backup}。"
                          + "；".join(rollback_errors))
            elif backup_ready:
                detail += f" 备份：{backup}"
            if isinstance(error, sqlite3.Error) or rollback_errors:
                raise OSError(detail) from error
            raise
        finally:
            for temporary in (db_copy, backup_tmp):
                try:
                    temporary.unlink(missing_ok=True)
                except OSError:
                    pass

        cleanup_pending = False
        try:
            shutil.rmtree(stage_root)
        except FileNotFoundError:
            pass
        except OSError:
            cleanup_pending = True
        if not cleanup_pending:
            try:
                with conn:
                    conn.execute("DELETE FROM library_clear_ops WHERE id = ?", (operation,))
            except sqlite3.Error:
                pass  # a stale committed marker is harmless and removed during startup recovery

        return result(cleanup_pending)
