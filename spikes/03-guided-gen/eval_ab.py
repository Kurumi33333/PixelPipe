"""Spike 1c: evaluate A/B runs. For every raw image in runs/*-<tag>/: run gates,
export a GIF in G5's suggested order, and print a summary incl. quota deltas.

Usage: python eval_ab.py a_none b_anchor c_anchor_guide
"""
import json
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).parent
PROCESS = HERE.parent / "02-slice-pixelize" / "process_v2.py"


def latest_run(tag: str) -> Path:
    return sorted(HERE.glob(f"runs/*-{tag}"))[-1]


def main(tags: list[str]) -> None:
    rows = []
    for tag in tags:
        run = latest_run(tag)
        meta = json.loads((run / "meta.json").read_text(encoding="utf-8"))
        qb, qa = meta.get("quota_before") or {}, meta.get("quota_after") or {}
        for raw in sorted(run.glob("raw_*.png")):
            conv = run / f"conv_{raw.stem.split('_')[1]}"
            subprocess.run([sys.executable, str(HERE / "gates.py"), str(raw), "--out", str(conv)], check=True, capture_output=True)
            rep = json.loads((conv / "gates.json").read_text(encoding="utf-8"))
            g5 = rep.get("G5_motion", ["-", {}])
            order = g5[1].get("suggested_order")
            if order:
                subprocess.run(
                    [sys.executable, str(PROCESS), str(raw), "--order", ",".join(map(str, order)), "--out", str(conv.with_name(conv.name + "_suggested"))],
                    check=True, capture_output=True,
                )
            rows.append({
                "group": tag, "image": raw.name,
                **{k.split("_")[0]: v[0] for k, v in rep.items() if k != "sheet"},
                "mean": g5[1].get("mean_step"), "max": g5[1].get("max_step"),
                "sugg_mean": g5[1].get("suggested_mean_step"), "sugg_max": g5[1].get("suggested_max_step"),
                "order": order,
                "sec": meta["elapsed_s"], "n_img": len(meta["images"]),
                "5h": f"{qb.get('five_hour_pct')}->{qa.get('five_hour_pct')}",
                "week": f"{qb.get('weekly_pct')}->{qa.get('weekly_pct')}",
            })
    (HERE / "ab_summary.json").write_text(json.dumps(rows, indent=2, ensure_ascii=False), encoding="utf-8")
    for r in rows:
        print(json.dumps(r, ensure_ascii=False))


if __name__ == "__main__":
    main(sys.argv[1:])
