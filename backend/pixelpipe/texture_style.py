"""EchoGround albedo checks shared by generation, acceptance, export and asset authors."""
from __future__ import annotations

import hashlib
from pathlib import Path

import numpy as np
from PIL import Image

from .config import REPO_ROOT

BASELINE = REPO_ROOT / "game/ProjectSettings/EchoGroundApproved.sha256"
LIMITS = {"grass": .30, "soil": .30, "moss": .30, "rock": .50, "stone": .50}


def check_tile(image: Image.Image, family: str) -> dict:
    if family not in LIMITS:
        raise ValueError("材质类型已停用，请重新选择参考材质。")
    if image.size != (128, 128):
        raise ValueError("地表颜色图必须为 128×128。")
    rgb = image.convert("RGB")
    if not rgb.getcolors(256):
        raise ValueError("地表颜色超过 256 色，请减少色阶。")
    y = np.asarray(rgb.convert("L"), dtype=np.float64)
    contrast = float(y.std())
    if contrast < 3:
        raise ValueError("缺少可辨认的像素颗粒，请增加局部明暗层次。")
    # Four grid origins reduce sensitivity to where the repeating tile starts.
    macro = max(float(np.roll(y, (i, j), (0, 1)).reshape(8, 16, 8, 16)
                      .mean(axis=(1, 3)).std()) for i in (0, 8) for j in (0, 8)) / contrast
    grain = sum(float(np.abs(y - np.roll(y, 1, axis)).mean()) for axis in (0, 1)) / (2 * contrast)
    if macro > LIMITS[family]:
        raise ValueError(f"大块明暗起伏过强（{macro:.2f}，上限 {LIMITS[family]:.2f}），请去掉写实光影，改用均匀重复的小色块。")
    if not .26 <= grain <= .92:
        raise ValueError(f"颗粒密度不合适（{grain:.2f}），请避免平滑渐变和逐像素噪点。")
    return {"macro": round(macro, 3), "grain": round(grain, 3)}


def approved_reference(path: Path) -> None:
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    if f"{digest}  {path.name}" not in BASELINE.read_text(encoding="utf8").splitlines():
        raise ValueError(f"{path.name} 未通过地表基准核验，禁止作为生图参考。")


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser(description="Check a tile before manual visual approval. Never edits the baseline.")
    parser.add_argument("family", choices=LIMITS)
    parser.add_argument("image", type=Path)
    args = parser.parse_args()
    with Image.open(args.image) as tile:
        print(check_tile(tile, args.family))
    print(hashlib.sha256(args.image.read_bytes()).hexdigest(), args.image.name, sep="  ")
