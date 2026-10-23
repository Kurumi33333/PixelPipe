"""Pixelize a PBR kit's texture set (albedo / normal / roughness) at a fixed native size per material.

    python scripts/kit_pixelize.py <kit_dir (has Textures/ and glTF/)> <out_dir>

Albedo: area-downsampled to the native size, quantized to a small palette (no dither), single-pixel speckle removed.
Normal: area-downsampled and renormalized (OpenGL / Unity convention, from Textures/Normals Godot-Unity).
Roughness: the roughness map (or the G channel of an ORM map), area-downsampled.
Every map is point-sampled in the engine, so lighting and specular highlights also step per pixel: that per-texel relief
is what gives pixel-art scenery its "texture" under a low sun.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image

# material -> (albedo, normal, roughness (file, channel or None), native size, palette colours)
SETS = {
    "WoodTrim": ("T_WoodTrim_BaseColor.png", "T_WoodTrim_Normal.png", ("T_WoodTrim_Roughness.png", None), 256, 24),
    "Plaster": ("T_Plaster_BaseColor.png", "T_Plaster_Normal.png", ("T_Plaster_ORM.png", 1), 192, 14),
    "RockTrim": ("T_RockTrim_BaseColor.png", "T_RockTrim_Normal.png", ("T_RockTrim_ORM.png", 1), 192, 18),
    "Brick": ("T_Brick_BaseColor.png", "T_Brick_Normal.png", ("T_Brick_Roughness.png", None), 192, 16),
    "RedBrick": ("T_RedBrick_BaseColor.png", "T_Brick_Normal.png", ("T_Brick_Roughness.png", None), 192, 16),
    "RoundTiles": ("T_RoundTiles_BaseColor.png", "T_RoundTiles_Normal.png", ("T_RoundTiles_Roughness.png", None), 256, 18),
    "UnevenBrick": ("T_UnevenBrick_BaseColor.png", "T_UnevenBrick_Normal.png", ("T_UnevenBrick_Roughness.png", None), 192, 16),
    "MetalOrnaments": ("../glTF/T_MetalOrnaments_BaseColor.png", None, ("../glTF/T_MetalOrnaments_Roughness.png", None), 128, 12),
}


def despeckle(idx: np.ndarray) -> np.ndarray:
    out = idx.copy(); h, w = idx.shape
    for y in range(h):
        for x in range(w):
            nb = [idx[(y - 1) % h, x], idx[(y + 1) % h, x], idx[y, (x - 1) % w], idx[y, (x + 1) % w]]
            if nb.count(nb[0]) == 4 and nb[0] != idx[y, x]:
                out[y, x] = nb[0]
    return out


def albedo(path: Path, n: int, colors: int) -> Image.Image:
    im = Image.open(path).convert("RGB").resize((n, n), Image.BOX)
    q = im.quantize(colors=colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    idx = despeckle(np.asarray(q).astype(np.int16)); pal = np.asarray(q.getpalette()[:colors * 3], np.uint8).reshape(-1, 3)
    return Image.fromarray(pal[np.clip(idx, 0, len(pal) - 1)])


def normal(path: Path, n: int) -> Image.Image:
    a = np.asarray(Image.open(path).convert("RGB").resize((n, n), Image.BOX)).astype(float) / 127.5 - 1
    a /= np.maximum(np.linalg.norm(a, axis=2, keepdims=True), 1e-6)
    return Image.fromarray(((a + 1) * 127.5).clip(0, 255).astype(np.uint8))


def rough(path: Path, ch, n: int) -> Image.Image:
    im = Image.open(path)
    im = im.convert("RGB").getchannel(ch) if ch is not None else im.convert("L")
    return im.resize((n, n), Image.BOX)


def main(kit: str, out: str) -> None:
    tex = Path(kit) / "Textures"; nrm = tex / "Normals Godot-Unity"; o = Path(out); o.mkdir(parents=True, exist_ok=True)
    for name, (a, nm, (r, ch), n, colors) in SETS.items():
        albedo(tex / a, n, colors).save(o / f"{name}_albedo.png")
        if nm:
            normal(nrm / nm if (nrm / nm).exists() else tex / nm, n).save(o / f"{name}_normal.png")
        rough(tex / r, ch, n).save(o / f"{name}_rough.png")
        print(name, n)
    # vine leaves: hard alpha mask, coloured in the shader
    v = Image.open(tex / "T_VineLeaf.png").convert("L").resize((128, 128), Image.BOX)
    Image.merge("RGBA", [v.point(lambda x: 255)] * 3 + [v.point(lambda x: 255 if x > 110 else 0)]).save(o / "Vine_albedo.png")


if __name__ == "__main__":
    main(*sys.argv[1:3])
