"""Spike: key poses first, then fill the cells between them (handbook §46, method A). Bran (villager_smith) walk_e.

  keyfill.py keys <n>          draw n 2x2 sheets of the 4 key poses (contact far-leg, passing, contact near-leg, passing)
  keyfill.py fill <keysheet> <variant> <n>   paste the picked key sheet's poses into a guide sheet and draw n completions
                               variant a8: 4x2, keys in cells 1,3,5,7, fill 4 cells; a12: 4x3, keys in cells 1,4,7,10, fill 8 cells
  keyfill.py eval              convert + gate every completion (and the approved walk_e), pick the best 8-frame loop
Run from the repo root with `uv run --directory backend python ../spikes/keyfill/keyfill.py ...`.
"""
import itertools
import json
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image

from pixelpipe import generation
from pixelpipe.config import REPO_ROOT, load_project
from pixelpipe.imaging.convert import chroma_mask, convert_sheet, detect_sprites, preview_gif, sheet_image
from pixelpipe.imaging.gait import g8_gait
from pixelpipe.imaging.gates import _steps, cyclic_order, side_signal, step_matrix, suggest_order
from pixelpipe.imaging.poseguide import draw_cell, pose_text_side

HERE = Path(__file__).resolve().parent
P = load_project("echo")
BRAN = P.root / "assets" / "approved" / "villager_smith"
DESIGN = BRAN / "design_sheet.png"
APPROVED_RAW = BRAN / "walk_e" / "source_raw.png"
KEY_FRAMES = [0, 2, 4, 6]   # mocap frames: contact (far leg ahead), passing, contact (near leg ahead), passing
MAGENTA = (255, 0, 255)

CHARACTER = ("a broad-shouldered village blacksmith man with short black hair and a thick stubble beard, a sleeveless brown leather smith "
             "apron over a rolled-sleeve grey shirt, dark trousers, heavy boots and a leather wrist guard, soot on his cheek. About four heads "
             "tall, slightly oversized head, compact torso, short limbs (same chibi build as the other townsfolk). Style: semi-chibi pixel art, "
             "crisp hard-edged pixels, limited palette, dark 1px outline, no anti-aliasing.")
HEAD = ('Call your built-in image generation tool exactly ONCE, then reply "done" and stop.\n'
        "The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.\n"
        "Do NOT run any shell commands, do NOT read, write, copy or move any files.\n\n")
CAMERA = ("three-quarter top-down view, like a classic 16-bit RPG: the camera is slightly above the character, the character faces right "
          "(side view, east) and walks in place")
BG = "solid flat magenta #FF00FF everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders."


def run(prompt: str, refs: list[Path], out: Path) -> dict:
    meta = generation.generate(prompt, refs, out, P.gen["timeout_s"], REPO_ROOT)
    print(out.name, meta["status"], meta["elapsed_s"], "s", meta["images"], flush=True)
    return meta


def draw_many(jobs: list[tuple[str, list[Path], Path]]) -> None:
    with ThreadPoolExecutor(3) as ex:
        list(ex.map(lambda j: run(*j), jobs))


# --- step 1: the key poses -------------------------------------------------------------------
def keys(n: int) -> None:
    guide = Image.new("RGB", (1536, 1024), MAGENTA)
    for i, f in enumerate(KEY_FRAMES):
        guide.paste(draw_cell(f, "e", (768, 512), n=8, limbs=True, body=True), ((i % 2) * 768, (i // 2) * 512))
    gp = HERE / "keys_guide.png"
    guide.save(gp)
    poses = pose_text_side("e", 8)
    lines = "\n".join(f"  {i + 1}. {poses[f]}" for i, f in enumerate(KEY_FRAMES))
    prompt = (HEAD + "Image content: the four KEY POSES of a pixel-art walk cycle for a 2D game, one pose per cell.\n"
              f"- Character: {CHARACTER}\n"
              f"- Camera: {CAMERA}.\n"
              "- Image 1 is this character's approved design sheet: draw exactly this character (colours, outfit, proportions); do not copy its layout.\n"
              "- Image 2 is an older walk sheet of the same character: match its size and pixel scale exactly (same height in pixels, same pixel "
              "block size). Its leg poses are WRONG (the legs barely move), do not copy the poses.\n"
              "- Image 3 is the pose guide (grey mannequin, construction only, never draw it): copy each cell's leg and arm positions.\n"
              f"- Poses, left-to-right, top row first:\n{lines}\n"
              "  The two contact poses (1 and 3) must be clearly different: in 1 the FAR leg is ahead, in 3 the NEAR leg is ahead; tell the "
              "legs apart by the near leg being drawn in front of the body and slightly lighter.\n"
              "- Layout: a strict grid of 2 columns x 2 rows, all cells the same size, one character per cell, centered, feet on the same "
              "baseline in every cell, same size in every cell.\n"
              f"- Background: {BG}\n- Image aspect: landscape, 3:2.\n")
    (HERE / "keys_prompt.md").write_text(prompt, encoding="utf-8")
    draw_many([(prompt, [DESIGN, APPROVED_RAW, gp], HERE / "runs" / f"keys_{i}") for i in range(n)])


# --- step 2: fill the cells between the keys --------------------------------------------------
def sprites(img: Image.Image, count: int) -> list[Image.Image]:
    rgb = np.asarray(img.convert("RGB")).astype(int)
    boxes = detect_sprites(~chroma_mask(rgb, MAGENTA))
    if len(boxes) != count:
        raise SystemExit(f"expected {count} sprites, found {len(boxes)}")
    return [img.convert("RGB").crop(b) for b in boxes]


VARIANTS = {"a8": (4, 2, 8, [0, 2, 4, 6]), "a12": (4, 3, 12, [0, 3, 6, 9])}


def fill(keysheet: Path, variant: str, n: int) -> None:
    cols, rows, frames, slots = VARIANTS[variant]
    ks = sprites(Image.open(keysheet), 4)
    cw, ch = 1536 // cols, 1024 // rows
    hmax = max(k.height for k in ks)
    s = min(1.0, (ch * 0.92) / hmax, (cw * 0.92) / max(k.width for k in ks))
    sheet = Image.new("RGB", (1536, 1024), MAGENTA)
    for k, slot in zip(ks, slots):
        if s < 1:
            k = k.resize((round(k.width * s), round(k.height * s)), Image.LANCZOS)
        x0, y0 = (slot % cols) * cw, (slot // cols) * ch
        base = y0 + round(ch * 0.96)
        sheet.paste(k, (x0 + (cw - k.width) // 2, base - k.height))
    gp = HERE / f"fill_{variant}_guide.png"
    sheet.save(gp)
    filled = ", ".join(str(i + 1) for i in slots)
    empty = [i for i in range(frames) if i not in slots]
    between = "\n".join(f"  - cell {i + 1}: the in-between pose halfway from cell {(max(s_ for s_ in slots if s_ < i)) + 1} to cell "
                        f"{(min([s_ for s_ in slots if s_ > i] or [frames])) % frames + 1}" for i in empty)
    prompt = (HEAD + "Image content: complete a pixel-art walk-cycle sprite sheet for a 2D game.\n"
              f"- Character: {CHARACTER}\n"
              f"- Camera: {CAMERA}.\n"
              "- Image 1 is this character's approved design sheet (identity only; do not copy its layout).\n"
              f"- Image 2 is the sprite sheet to complete: a strict grid of {cols} columns x {rows} rows, frames left-to-right, top row first. "
              f"Cells {filled} already hold the approved KEY POSES of the walk (contact, passing, opposite contact, passing). Keep those cells "
              "exactly as they are: same pose, same position, same size, same pixels.\n"
              "- Draw the empty cells so the whole sheet plays as one smooth, evenly timed loop (the last cell flows back into the first):\n"
              f"{between}\n"
              "  Each in-between frame is the same character at the same size and pixel scale as the keys, with legs, arms and body exactly "
              "halfway between its two neighbouring keys.\n"
              "- Output the full sheet: same grid, same cell size, every character centered in its cell with the feet on the same baseline.\n"
              f"- Background: {BG}\n- Image aspect: landscape, 3:2.\n")
    (HERE / f"fill_{variant}_prompt.md").write_text(prompt, encoding="utf-8")
    draw_many([(prompt, [DESIGN, gp], HERE / "runs" / f"fill_{variant}_{i}") for i in range(n)])


# --- step 3: measure ------------------------------------------------------------------------
def best_loop(frames, k: int = 8, must: tuple[int, ...] = ()) -> dict:
    """Best k-frame loop that keeps the drawn order: every k-subset of the frames (holding the `must` frames, 0-based), played in order
    and wrapped. Without `must` the smoothest loop simply leaves out the big poses (passing), so the keys are always kept."""
    D = step_matrix(frames)
    subsets = [o for o in itertools.combinations(range(len(frames)), k) if set(must) <= set(o)]
    best = min(subsets, key=lambda o: (max(_steps(D, o)), sum(_steps(D, o))))
    st = _steps(D, best)
    return {"order": [i + 1 for i in best], "steps": [round(x, 1) for x in st], "mean_step": round(float(np.mean(st)), 2), "max_step": round(max(st), 2)}


def measure(raw: Path, frames_n: int, out: Path) -> dict:
    conv = convert_sheet(Image.open(raw), MAGENTA, frames_n, 32, equalize=True)
    fr = conv.frames
    drawn = cyclic_order(fr)
    res = {"raw": str(raw.relative_to(REPO_ROOT)), "block_px": [round(x, 2) for x in conv.block_px], "native": conv.native_sizes,
           "drawn_order": {k: drawn[k] for k in ("steps", "mean_step", "max_step")}}
    if frames_n == 8:
        sug = suggest_order(fr, P.gates, use_cycle=False)
        res["suggested"] = {k: sug[k] for k in ("order", "steps", "mean_step", "max_step")}
    else:
        res["best_loop"] = best_loop(fr, must=tuple(VARIANTS["a12"][3]))
    # a fill sheet's drawn order is the intended one (the keys fix it); the approved clip was reordered by hand
    pick = res["best_loop"]["order"] if frames_n != 8 else (res["suggested"]["order"] if "runs" not in str(raw) else None)
    for name, order in (("drawn", list(range(1, frames_n + 1))), ("pick", pick)):
        if not order:
            continue
        v, d = g8_gait(fr, order, False, P.gates, True)
        res[f"G8_{name}"] = {"verdict": v, **{k: d[k] for k in d if k in ("head_diff", "head_w", "glitch", "bob", "bob_jump", "area_dev", "max_step", "leg_amp", "fails", "warns")}}
        res[f"side_{name}"] = [round(side_signal(fr[i - 1]), 1) for i in order]
        out.mkdir(parents=True, exist_ok=True)
        sheet_image(fr, order).save(out / f"{name}_sheet.png")
        preview_gif(fr, order, 120, out / f"{name}.gif")
    return res


def evaluate() -> None:
    rows = [("approved", APPROVED_RAW, 8)]
    for d in sorted((HERE / "runs").glob("fill_*")):
        for raw in sorted(d.glob("raw_*.png")):
            rows.append((f"{d.name}/{raw.stem}", raw, 12 if "a12" in d.name else 8))
    report = {}
    for name, raw, n in rows:
        try:
            report[name] = measure(raw, n, HERE / "eval" / name.replace("/", "_"))
        except Exception as e:  # noqa: BLE001 — a sheet the converter rejects is a result too
            report[name] = {"error": str(e)}
        print(name, json.dumps(report[name], ensure_ascii=False), flush=True)
    (HERE / "eval" / "report.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
    compare(report)


def compare(report: dict) -> None:
    """One gif with every clip side by side, each in the order it would ship (approved: its hand order; a8: drawn; a12: picked loop)."""
    clips = []
    for name, r in report.items():
        if "error" in r:
            continue
        d = HERE / "eval" / name.replace("/", "_")
        kind = "pick" if (d / "pick.gif").is_file() else "drawn"
        g = Image.open(d / f"{kind}.gif")
        frames = []
        for i in range(g.n_frames):
            g.seek(i)
            frames.append(g.convert("RGBA"))
        clips.append((name.split("/")[0], frames))
    n = 8
    h = max(c[1][0].height for c in clips)
    w = sum(c[1][0].width for c in clips) + 8 * (len(clips) - 1)
    out = []
    for i in range(n):
        canvas = Image.new("RGBA", (w, h), (58, 64, 72, 255))
        x = 0
        for _, fr in clips:
            f = fr[i % len(fr)]
            canvas.alpha_composite(f, (x, h - f.height))
            x += f.width + 8
        out.append(canvas.convert("RGB"))
    out[0].save(HERE / "eval" / "compare.gif", save_all=True, append_images=out[1:], duration=120, loop=0)
    strip = Image.new("RGB", (w, h * n), (58, 64, 72))
    for i, f in enumerate(out):
        strip.paste(f, (0, i * h))
    strip.save(HERE / "eval" / "compare_strip.png")
    print("order:", [c[0] for c in clips])


if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "keys":
        keys(int(sys.argv[2]))
    elif cmd == "fill":
        fill(Path(sys.argv[2]), sys.argv[3], int(sys.argv[4]))
    elif cmd == "eval":
        evaluate()
