"""Roster transaction and startup recovery spanning SQLite and project files."""
from __future__ import annotations

import sqlite3
import uuid
from contextlib import contextmanager
from pathlib import Path

from .store import now
from .wb_files import FileMutationBatch, _atomic_write_bytes, _recovery_path


class RosterTransactionMixin:
    def _recover_roster_apply_stages(self) -> None:
        """Finalize committed roster applies or restore files left by an interrupted apply."""
        bdir = self.p.root / "backups" / "roster"
        if bdir.is_symlink():
            raise OSError(f"资产方案暂存目录不能是符号链接：{bdir}")
        if bdir.exists() and not bdir.is_dir():
            raise OSError(f"资产方案暂存路径不是文件夹：{bdir}")
        if bdir.exists():
            for stage in sorted(bdir.glob(".roster-apply-*.staging")):
                if stage.is_symlink() or not stage.is_dir():
                    raise OSError(f"资产方案暂存路径不是普通文件夹：{stage}")
                token = stage.name[len(".roster-apply-"):-len(".staging")]
                if not token or not all(c in "0123456789abcdef" for c in token.lower()):
                    continue
                record = self.db.one("SELECT staging_path FROM roster_apply_ops WHERE id = ?", token)
                batch = FileMutationBatch.resume(self.p.root, stage, token, [self._heights_file()])
                if record:
                    expected = stage.relative_to(self.p.root).as_posix()
                    if record["staging_path"] != expected:
                        raise OSError(f"资产方案恢复记录与暂存目录不一致：{stage}")
                    try:
                        batch.finalize()
                    except OSError:
                        continue  # the database commit is complete; retry leftover cleanup next start
                    try:
                        with self.db.transaction() as conn:
                            conn.execute("DELETE FROM roster_apply_ops WHERE id = ?", (token,))
                    except sqlite3.Error:
                        continue  # a missing stage lets the next startup clear this marker
                else:
                    batch.rollback()

        for record in self.db.all("SELECT id, staging_path FROM roster_apply_ops"):
            stage = _recovery_path(self.p.root, record["staging_path"])
            if not stage.exists() and not stage.is_symlink():
                with self.db.transaction() as conn:
                    conn.execute("DELETE FROM roster_apply_ops WHERE id = ?", (record["id"],))

    def _write_project_file(self, path: Path, data: bytes) -> None:
        """Route file changes made during a roster apply through its staged rollback batch."""
        batch = self._current_file_batch()
        if batch:
            batch.write_bytes(path, data)
            return
        _atomic_write_bytes(path, data, uuid.uuid4().hex)

    def _current_file_batch(self) -> FileMutationBatch | None:
        return getattr(self._file_batch_local, "batch", None)

    def _new_file_mutation_batch(self, token: str) -> FileMutationBatch:
        return FileMutationBatch(self.p.root, self.p.root / "backups" / "roster", token, [self._heights_file()])

    @contextmanager
    def _roster_file_transaction(self):
        """Commit roster database changes and their project-file writes as one recoverable operation."""
        if self._current_file_batch():
            raise RuntimeError("资产方案写入不能嵌套")
        token = uuid.uuid4().hex
        batch = None
        previous = getattr(self._file_batch_local, "batch", None)
        try:
            with self.db.transaction() as conn:
                batch = self._new_file_mutation_batch(token)
                self._file_batch_local.batch = batch
                conn.execute("INSERT INTO roster_apply_ops (id, staging_path, created_at) VALUES (?, ?, ?)",
                             (token, batch.stage_root.relative_to(self.p.root).as_posix(), now()))
                yield conn
                batch.commit()
        except BaseException as error:
            if batch is not None and batch.stage_root.exists():
                try:
                    batch.rollback()
                except BaseException as recovery_error:
                    raise recovery_error from error
            raise
        else:
            try:
                batch.finalize()
            except OSError:
                pass  # the committed marker lets startup finish cleanup
            else:
                try:
                    with self.db.transaction() as conn:
                        conn.execute("DELETE FROM roster_apply_ops WHERE id = ?", (token,))
                except sqlite3.Error:
                    pass  # the missing stage lets startup clear a leftover marker
        finally:
            if previous is None:
                try:
                    del self._file_batch_local.batch
                except AttributeError:
                    pass
            else:
                self._file_batch_local.batch = previous

    def _library_recovery_path(self, relative: str | None) -> Path:
        """Resolve a recovery path without permitting absolute paths or traversal."""
        if not isinstance(relative, str) or not relative:
            raise OSError("资产清理恢复清单中的路径无效")
        path = Path(relative)
        if path.is_absolute() or any(part in {"", ".", ".."} for part in path.parts):
            raise OSError(f"资产清理恢复清单中的路径无效：{relative}")
        resolved = self.p.root / path
        try:
            resolved.relative_to(self.p.root)
            resolved.resolve().relative_to(self.p.root.resolve())
        except (ValueError, OSError) as error:
            raise OSError(f"资产清理恢复路径超出项目目录：{relative}") from error
        return resolved
