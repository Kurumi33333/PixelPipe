"""Normal maps: the wrapper around the external CLI, and the script that fills them in beside an exported pack.

Every test here needs the built `spritefusion-sprite-normals` binary, so they all skip when it is not there — a checkout
without it still runs the suite.
"""
import io
import json
import sys
from pathlib import Path

import numpy as np
import pytest
from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))

import sprite_normals as script  # noqa: E402

from pixelpipe import spritenormals  # noqa: E402

pytestmark = pytest.mark.skipif(not spritenormals.available(), reason=f"no sprite-normals CLI at {spritenormals.BIN}")

CELL = (8, 12)


def _sheet(clip_frames: int = 2) -> Image.Image:
    """A two-frame 8x12 sheet: one opaque rectangle per frame, transparent around it."""
    img = Image.new("RGBA", (CELL[0] * clip_frames, CELL[1]), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    for i in range(clip_frames):
        draw.rectangle([i * CELL[0] + 1, 1, i * CELL[0] + 6, 10], fill=(200, 60, 60, 255))
    return img


def test_normal_map_keeps_the_size_and_the_alpha():
    src = _sheet()
    buf = io.BytesIO()
    src.save(buf, format="PNG")
    nrm = spritenormals.normal_map(buf.getvalue(), CELL)
    assert nrm, "the CLI is there, so a map must come back"
    out = Image.open(io.BytesIO(nrm)).convert("RGBA")
    assert out.size == src.size
    a_src, a_out = np.array(src), np.array(out)
    assert np.array_equal(a_out[..., 3], a_src[..., 3])   # same silhouette: alpha is carried over, not recomputed
    opaque = a_out[a_src[..., 3] > 0][:, :3]
    assert len(opaque) and not np.all(opaque == np.array([128, 128, 255]))   # real relief, not a flat map


def test_sheet_not_cut_into_whole_cells_is_an_error():
    src = _sheet()
    buf = io.BytesIO()
    src.save(buf, format="PNG")
    with pytest.raises(ValueError):
        spritenormals.normal_map(buf.getvalue(), (7, 12))


def test_normal_name_sits_beside_the_clip():
    assert spritenormals.NORMAL_SUFFIX == "_n.png"
    assert spritenormals.normal_name("walk_s") == "walk_s_n.png"


def test_script_writes_the_map_and_records_it_in_the_manifest(tmp_path: Path):
    clip = "walk_s"
    _sheet().save(tmp_path / f"{clip}.png")
    manifest = {"pixelpipe_version": 1, "character": "nomi", "clip": clip, "texture": f"{clip}.png", "cell": list(CELL)}
    mf = tmp_path / f"{clip}.pixelpipe.json"
    mf.write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    assert script.main(["--root", str(tmp_path)]) == 0
    assert (tmp_path / "walk_s_n.png").is_file()
    written = json.loads(mf.read_text(encoding="utf-8"))
    assert written["normal"] == "walk_s_n.png"
    assert list(written)[:5] == ["pixelpipe_version", "character", "clip", "texture", "cell"]   # key order kept

    # without --force the existing map is left alone, with it the clip is remade
    first = (tmp_path / "walk_s_n.png").read_bytes()
    assert script.main(["--root", str(tmp_path)]) == 0
    assert (tmp_path / "walk_s_n.png").read_bytes() == first
    assert script.main(["--root", str(tmp_path), "--force", "--strength", "2.0"]) == 0
    assert (tmp_path / "walk_s_n.png").is_file()


def test_settle_removes_flicker_between_idle_frames_but_keeps_form():
    # two frames, the same body, one pixel's brightness differs: raw normals differ there, settled ones agree
    src = _sheet()
    px = src.load()
    for x in range(1, 7):
        for y in range(1, 11):
            px[x + CELL[0], y] = (200, 60, 60, 255)
    px[3 + CELL[0], 4] = (255, 255, 255, 255)
    buf = io.BytesIO()
    src.save(buf, format="PNG")
    raw = spritenormals.normal_map(buf.getvalue(), CELL)
    out = np.array(Image.open(io.BytesIO(spritenormals.settle(raw, CELL, 1.0))).convert("RGBA")).astype(int)
    a, b = out[:, :CELL[0]], out[:, CELL[0]:]
    assert np.abs(a[..., :3] - b[..., :3]).max() <= 2          # the frames now agree
    assert np.array_equal(a[..., 3], np.array(src)[:, :CELL[0], 3])   # alpha untouched
    assert spritenormals.settle(raw, CELL, 0.0) == raw          # 0 = off
    assert spritenormals.settle_for("idle_s") > 0 and spritenormals.settle_for("battle_idle_e") > 0 and spritenormals.settle_for("walk_s") == 0
