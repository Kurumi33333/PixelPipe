"""Spike 1d: candidate wall. For runs/*-gacha*: gates + suggested order, then two GIFs
(original order / suggested order) with the benchmark in the first column.

Usage: python gacha_wall.py [--fps-ms 120]
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageDraw

import numpy as np

from cycle_check import check as cycle_check, cycle_aware_order
from gates import leg_signal

HERE = Path(__file__).parent
PROCESS = HERE.parent / "02-slice-pixelize" / "process_v2.py"
BENCH = HERE.parents[1] / "projects" / "echo" / "assets" / "approved" / "adventurer_bench" / "walk_s" / "walk_s_sheet.png"
BG = (58, 64, 72, 255)


def frames_of(sheet_png: Path) -> list[Image.Image]:
    sheet = Image.open(sheet_png).convert("RGBA")
    cw = sheet.width // 8
    return [sheet.crop((i * cw, 0, (i + 1) * cw, sheet.height)) for i in range(8)]


def wall(columns: list[tuple[str, list[Image.Image]]], out: Path, ms: int, zoom: int = 4) -> None:
    W = max(f[0].width for _, f in columns)
    H = max(f[0].height for _, f in columns)
    gap, label_h = 8, 14
    seq = []
    for k in range(8):
        c = Image.new("RGBA", ((W + gap) * len(columns), H + label_h), BG)
        d = ImageDraw.Draw(c)
        for j, (name, fr) in enumerate(columns):
            f = fr[k]
            x = j * (W + gap)
            c.alpha_composite(f, (x + (W - f.width) // 2, label_h + H - f.height))
            d.text((x + 2, 1), name, fill=(230, 230, 230, 255))
        seq.append(c.convert("RGB").resize((c.width * zoom, c.height * zoom), Image.NEAREST))
    seq[0].save(out, save_all=True, append_images=seq[1:], duration=ms, loop=0)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--fps-ms", type=int, default=120)
    ap.add_argument("--pattern", default="gacha", help="run tag prefix, e.g. gacha / noanchor")
    args = ap.parse_args()

    runs = sorted(HERE.glob(f"runs/*-{args.pattern}*"))
    print("bench")
    bench_cycle = cycle_check(BENCH.parent)
    bench_label = f"bench {'OK' if bench_cycle['complete'] else 'x'}"
    orig_cols, sugg_cols, rows = [(bench_label, frames_of(BENCH))], [(bench_label, frames_of(BENCH))], []
    for n, run in enumerate(runs, 1):
        meta = json.loads((run / "meta.json").read_text(encoding="utf-8"))
        for raw in sorted(run.glob("raw_*.png")):
            label = f"#{n}" + (f"{raw.stem[-1]}" if len(meta["images"]) > 1 else "")
            conv = run / f"conv_{raw.stem.split('_')[1]}"
            r = subprocess.run([sys.executable, str(HERE / "gates.py"), str(raw), "--out", str(conv)], capture_output=True, text=True)
            if r.returncode != 0 or not (conv / "gates.json").exists():
                rows.append({"cand": label, "error": r.stderr[-300:]})
                continue
            rep = json.loads((conv / "gates.json").read_text(encoding="utf-8"))
            g5 = rep.get("G5_motion", ["fail", {}])[1]
            # Prefer a smooth order that is also a complete left/right cycle.
            fr = [np.asarray(Image.open(p).convert("RGBA")) for p in sorted((conv / "frames").glob("*.png"))]
            L = [leg_signal(f) for f in fr]
            D = [[float(np.abs(a - b).mean()) for b in L] for a in L]
            order, found = cycle_aware_order(fr, D)
            order = [i + 1 for i in order]
            sugg = conv.with_name(conv.name + "_suggested")
            subprocess.run([sys.executable, str(PROCESS), str(raw), "--order", ",".join(map(str, order)), "--out", str(sugg)], check=True, capture_output=True)
            print(label)
            cyc = cycle_check(sugg)
            mark = "OK" if cyc["complete"] else "x"
            orig_cols.append((label, frames_of(conv / "walk_s_sheet.png")))
            sugg_cols.append((f"{label} {mark} {cyc['amp_balance']:.2f}", frames_of(sugg / "walk_s_sheet.png")))
            rows.append({
                "cand": label, "run": run.name,
                **{k.split("_")[0]: v[0] for k, v in rep.items() if k != "sheet"},
                "orig": [g5.get("mean_step"), g5.get("max_step")],
                "sugg": [g5.get("suggested_mean_step"), g5.get("suggested_max_step")],
                "order": order, "g5_order": g5.get("suggested_order"), "complete_order_found": found, "cycle": cyc, "sec": meta["elapsed_s"], "n_img": len(meta["images"]),
                "quota": [meta.get("quota_before", {}) and meta["quota_before"].get("weekly_pct"),
                          meta.get("quota_after", {}) and meta["quota_after"].get("weekly_pct")],
            })
    wall(orig_cols, HERE / f"{args.pattern}_wall_original.gif", args.fps_ms)
    wall(sugg_cols, HERE / f"{args.pattern}_wall_suggested.gif", args.fps_ms)
    (HERE / f"{args.pattern}_summary.json").write_text(json.dumps(rows, indent=2, ensure_ascii=False), encoding="utf-8")
    for r in rows:
        print(json.dumps(r, ensure_ascii=False))


if __name__ == "__main__":
    main()
