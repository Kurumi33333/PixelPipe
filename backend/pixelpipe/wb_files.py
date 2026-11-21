"""Atomic project-file writes and recoverable staging manifests."""
from __future__ import annotations

import hashlib
import json
import os
import shutil
import time
from pathlib import Path


def _replace_copy(src: Path, dst: Path) -> None:
    """Put a copy of `src` at `dst` by writing a side file and renaming it over. Opening the old file for writing (what `shutil.copy` does)
    truncates it, and Windows refuses that with Errno 22 / 13 while a scanner or viewer has the file just opened; renaming over it does not
    need the old file to be free. A few retries cover the rest."""
    tmp = dst.with_name(dst.name + ".tmp")
    for attempt in range(8):
        try:
            shutil.copyfile(src, tmp)
            os.replace(tmp, dst)
            return
        except OSError:
            tmp.unlink(missing_ok=True)
            if attempt == 7:
                raise
            time.sleep(0.4)

def _atomic_write_bytes(path: Path, data: bytes, token: str) -> None:
    """Replace one file without exposing a partially written version."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(f".{path.name}.{token}.tmp")
    try:
        with temporary.open("wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        try:
            temporary.unlink(missing_ok=True)
        except OSError:
            pass


class FileMutationBatch:
    """Stage project-file writes/deletes so a failed roster apply can restore every touched path."""

    def __init__(self, root: Path, stage_parent: Path, token: str, allowed_external: list[Path] | None = None):
        self.root = root.resolve()
        self.allowed_external = {Path(path).resolve() for path in allowed_external or []}
        parent = self._safe_path(stage_parent)
        self.token = token
        self.stage_root = parent / f".roster-apply-{token}.staging"
        if self.stage_root.exists() or self.stage_root.is_symlink():
            raise FileExistsError(f"暂存目录已存在：{self.stage_root}")
        self.stage_root.mkdir(parents=True)
        (self.stage_root / "new").mkdir()
        (self.stage_root / "old").mkdir()
        self.manifest = {"version": 1, "entries": [], "created": []}
        try:
            self._save_manifest()
        except Exception:
            shutil.rmtree(self.stage_root, ignore_errors=True)
            raise

    @classmethod
    def resume(cls, root: Path, stage_root: Path, token: str, allowed_external: list[Path] | None = None) -> "FileMutationBatch":
        batch = cls.__new__(cls)
        batch.root = root.resolve()
        batch.allowed_external = {Path(path).resolve() for path in allowed_external or []}
        batch.stage_root = Path(stage_root)
        batch.token = token
        if batch.stage_root.is_symlink() or not batch.stage_root.is_dir():
            raise OSError(f"资产方案暂存目录不是普通文件夹：{batch.stage_root}")
        batch.stage_root = Path(os.path.abspath(batch.stage_root))
        try:
            batch.stage_root.relative_to(batch.root)
            batch.stage_root.parent.resolve().relative_to(batch.root)
        except (ValueError, OSError) as error:
            raise OSError(f"资产方案暂存目录超出项目目录：{batch.stage_root}") from error
        manifest_path = batch.stage_root / "manifest.json"
        if not manifest_path.is_file():
            batch.manifest = {"version": 1, "entries": [], "created": []}
            return batch
        try:
            batch.manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as error:
            raise OSError(f"资产方案暂存清单无法读取：{manifest_path}") from error
        if batch.manifest.get("version") != 1 or not isinstance(batch.manifest.get("entries"), list):
            raise OSError(f"资产方案暂存清单格式无效：{manifest_path}")
        return batch

    def _external_target(self, path: Path) -> Path:
        target = Path(path).resolve()
        if target not in self.allowed_external:
            raise OSError(f"方案写入路径不在允许的外部文件列表中：{target}")
        if target.is_symlink() or not target.parent.is_dir():
            raise OSError(f"外部方案写入目标或其目录无效：{target}")
        parent = target.parent
        while parent != parent.parent:
            if parent.is_symlink():
                raise OSError(f"方案写入路径不能经过符号链接：{parent}")
            parent = parent.parent
        return target

    def _target(self, path: Path) -> tuple[Path, bool]:
        candidate = Path(path)
        if not candidate.is_absolute():
            candidate = self.root / candidate
        candidate = Path(os.path.abspath(candidate))
        for allowed in self.allowed_external:
            if candidate == allowed:
                return self._external_target(candidate), True
        return self._safe_path(candidate), False

    def _entry_target(self, entry: dict) -> Path:
        if entry.get("external"):
            return self._external_target(Path(entry["path"]))
        return self._safe_path(self.root / entry["path"])

    def _safe_path(self, path: Path) -> Path:
        candidate = Path(path)
        if not candidate.is_absolute():
            candidate = self.root / candidate
        candidate = Path(os.path.abspath(candidate))
        try:
            relative = candidate.relative_to(self.root)
            candidate.parent.resolve().relative_to(self.root)
        except (ValueError, OSError) as error:
            raise OSError(f"方案写入路径超出项目目录：{candidate}") from error
        if not relative.parts:
            raise OSError("方案不能替换项目根目录")
        parent = candidate.parent
        while parent != self.root:
            if parent.is_symlink():
                raise OSError(f"方案写入路径不能经过符号链接：{parent}")
            parent = parent.parent
        if candidate.is_symlink():
            raise OSError(f"方案写入路径不能是符号链接：{candidate}")
        stage_root = getattr(self, "stage_root", None)
        if stage_root and (candidate == stage_root or stage_root in candidate.parents):
            raise OSError("方案不能修改自己的暂存目录")
        return candidate

    def _stage_path(self, relative: str) -> Path:
        return self.stage_root / relative

    def _save_manifest(self) -> None:
        _atomic_write_bytes(self.stage_root / "manifest.json",
                            json.dumps(self.manifest, ensure_ascii=False, indent=1).encode("utf-8"), self.token)

    def _entry(self, target: Path) -> dict | None:
        external = target in self.allowed_external
        value = str(target) if external else target.relative_to(self.root).as_posix()
        return next((entry for entry in self.manifest["entries"]
                     if bool(entry.get("external")) == external and entry["path"] == value), None)

    def write_bytes(self, path: Path, data: bytes) -> None:
        target, external = self._target(path)
        existing = self._entry(target)
        if existing:
            if existing["kind"] != "write":
                raise OSError(f"同一方案不能同时写入和删除：{target}")
            _atomic_write_bytes(self._stage_path(existing["staged"]), data, self.token)
            existing["new_sha256"] = hashlib.sha256(data).hexdigest()
            self._save_manifest()
            return
        if target.exists() and not target.is_file():
            raise OSError(f"方案写入目标不是普通文件：{target}")
        if external:
            if not target.parent.is_dir():
                raise OSError(f"外部方案写入目录不存在：{target.parent}")
        else:
            self._register_missing_parents(target.parent)
        index = f"{len(self.manifest['entries']):06d}"
        had_original = target.is_file()
        backup = f"old/{index}" if had_original else None
        staged = f"new/{index}"
        original = target.read_bytes() if had_original else None
        if had_original:
            _atomic_write_bytes(self._stage_path(backup), original, self.token)
        _atomic_write_bytes(self._stage_path(staged), data, self.token)
        self.manifest["entries"].append({
            "path": str(target) if external else target.relative_to(self.root).as_posix(), "external": external,
            "kind": "write", "had_original": had_original,
            "backup": backup, "staged": staged, "original_sha256": hashlib.sha256(original).hexdigest() if original is not None else None,
            "new_sha256": hashlib.sha256(data).hexdigest(), "applied": False,
        })
        self._save_manifest()

    def remove_path(self, path: Path) -> int:
        target, external = self._target(path)
        if external:
            raise OSError(f"方案不能删除外部路径：{target}")
        existing = self._entry(target)
        if existing:
            raise OSError(f"同一方案重复修改路径：{target}")
        if not target.exists() and not target.is_symlink():
            return 0
        if target.is_symlink():
            raise OSError(f"方案删除路径不能是符号链接：{target}")
        if not target.is_file() and not target.is_dir():
            raise OSError(f"方案删除目标不是普通文件或目录：{target}")
        index = f"{len(self.manifest['entries']):06d}"
        count = sum(1 for item in target.rglob("*") if item.is_file()) if target.is_dir() else 1
        self.manifest["entries"].append({
            "path": target.relative_to(self.root).as_posix(), "kind": "remove", "had_original": True,
            "backup": f"old/{index}", "staged": None, "applied": False,
        })
        self._save_manifest()
        return count

    def register_created(self, path: Path) -> None:
        target = self._safe_path(path)
        relative = target.relative_to(self.root).as_posix()
        if relative not in self.manifest["created"]:
            self.manifest["created"].append(relative)
            self._save_manifest()

    def _register_missing_parents(self, path: Path) -> None:
        target = Path(os.path.abspath(path if path.is_absolute() else self.root / path))
        if target == self.root:
            return
        target = self._safe_path(target)
        missing = []
        parent = target
        while parent != self.root and not parent.exists():
            missing.append(parent)
            parent = parent.parent
        for directory in reversed(missing):
            self.register_created(directory)

    def commit(self) -> None:
        for entry in self.manifest["entries"]:
            target = self._entry_target(entry)
            backup = self._stage_path(entry["backup"]) if entry.get("backup") else None
            if entry["kind"] == "write":
                if entry["had_original"]:
                    if not target.is_file() or hashlib.sha256(target.read_bytes()).hexdigest() != entry["original_sha256"]:
                        raise OSError(f"文件在方案写入期间发生变化：{target}")
                elif target.exists() or target.is_symlink():
                    raise OSError(f"方案写入目标已被其他操作创建：{target}")
                staged = self._stage_path(entry["staged"])
                if entry.get("external"):
                    _atomic_write_bytes(target, staged.read_bytes(), self.token)
                else:
                    target.parent.mkdir(parents=True, exist_ok=True)
                    if target.parent.stat().st_dev != self.stage_root.stat().st_dev:
                        raise OSError(f"暂存目录与目标文件不在同一磁盘，无法原子替换：{target}")
                    os.replace(staged, target)
            else:
                if not target.exists() or not backup:
                    raise OSError(f"方案删除目标已改变：{target}")
                if target.stat().st_dev != self.stage_root.stat().st_dev:
                    raise OSError(f"暂存目录与删除目标不在同一磁盘，无法原子移动：{target}")
                os.replace(target, backup)
            entry["applied"] = True
            self._save_manifest()

    @staticmethod
    def _remove(path: Path) -> None:
        if path.is_symlink() or path.is_file():
            path.unlink(missing_ok=True)
        elif path.is_dir():
            shutil.rmtree(path)

    def rollback(self) -> None:
        errors = []
        for entry in reversed(self.manifest["entries"]):
            target = self._entry_target(entry)
            backup = self._stage_path(entry["backup"]) if entry.get("backup") else None
            try:
                if entry["kind"] == "write":
                    staged = self._stage_path(entry["staged"])
                    current = hashlib.sha256(target.read_bytes()).hexdigest() if target.is_file() else None
                    if entry["had_original"]:
                        if backup and backup.is_file():
                            if current == entry.get("original_sha256"):
                                pass  # this entry never reached its target, or it is already restored
                            elif current == entry.get("new_sha256") or (current is None and (entry.get("applied") or not entry.get("external") and not staged.exists())):
                                _atomic_write_bytes(target, backup.read_bytes(), self.token)
                            elif entry.get("applied") or not entry.get("external") and not staged.exists():
                                raise OSError(f"文件在方案回滚期间发生变化：{target}")
                        elif current != entry.get("original_sha256"):
                            raise OSError(f"原文件与暂存副本都缺失：{target}")
                    elif entry.get("external"):
                        if current == entry.get("new_sha256"):
                            target.unlink()
                    elif not staged.exists():
                        if current == entry.get("new_sha256"):
                            self._remove(target)
                        elif current is not None:
                            raise OSError(f"文件在方案回滚期间发生变化：{target}")
                    target.with_name(f".{target.name}.{self.token}.tmp").unlink(missing_ok=True)
                elif backup and backup.exists():
                    if target.exists() or target.is_symlink():
                        raise OSError(f"恢复时原路径重新出现：{target}")
                    target.parent.mkdir(parents=True, exist_ok=True)
                    os.replace(backup, target)
                elif not target.exists():
                    raise OSError(f"原路径与暂存副本都缺失：{target}")
            except OSError as error:
                errors.append(str(error))
        if not errors:
            for relative in reversed(self.manifest.get("created", [])):
                try:
                    target = self._safe_path(self.root / relative)
                    if target.is_dir() and not target.is_symlink():
                        try:
                            target.rmdir()
                        except OSError:
                            if target.exists() and not any(target.iterdir()):
                                raise
                    else:
                        target.unlink(missing_ok=True)
                except OSError as error:
                    errors.append(str(error))
        if errors:
            raise OSError(f"方案自动恢复未完成；暂存目录已保留：{self.stage_root}。" + "；".join(errors))
        self.finalize()

    def finalize(self) -> None:
        shutil.rmtree(self.stage_root, ignore_errors=False)


def _recovery_path(root: Path, relative: str | None) -> Path:
    """Resolve a recovery path without permitting absolute paths or traversal."""
    if not isinstance(relative, str) or not relative:
        raise OSError("资产清理恢复清单中的路径无效")
    path = Path(relative)
    if path.is_absolute() or any(part in {"", ".", ".."} for part in path.parts):
        raise OSError(f"资产清理恢复清单中的路径无效：{relative}")
    resolved = root / path
    try:
        resolved.relative_to(root)
        resolved.resolve().relative_to(root.resolve())
    except (ValueError, OSError) as error:
        raise OSError(f"资产清理恢复路径超出项目目录：{relative}") from error
    return resolved
