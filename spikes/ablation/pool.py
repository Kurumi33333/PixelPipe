"""Frame-level selection from a pool of drawn sheets: for each of the 8 slots pick the drawn frame whose legs match the mocap pose best,
keep the upper body consistent, and chain the picks with a continuity penalty (Viterbi over the cycle)."""
import sys
sys.path.insert(0, "."); sys.path.insert(0, "../spikes/ablation")
import numpy as np
from PIL import Image
import analyze as A

def mask_dist(a, b):
    h, w = max(a.shape[0], b.shape[0]), max(a.shape[1], b.shape[1])
    pa = np.zeros((h, w), bool); pa[:a.shape[0], :a.shape[1]] = a
    pb = np.zeros((h, w), bool); pb[:b.shape[0], :b.shape[1]] = b
    u = (pa | pb).sum(); return 1 - (pa & pb).sum() / u if u else 0

def lower(f):
    m = f[..., 3] > 127; ys = np.nonzero(m.any(1))[0]; t, b = ys.min(), ys.max(); h = b - t + 1
    return m[t + int(h * .55): b + 1], (np.median(np.nonzero(m[t:t + int(h * .26)])[1]))

def run(conds=None, out="../previews/pool_walk_e.gif", lam=2.0, topk=6):
    pool = []
    for d in sorted((A.HERE / "runs").glob("*_*")):
        c = d.name.rsplit("_", 1)[0]
        if conds and c not in conds: continue
        r = A.analyse(d / "raw_1.png")
        for i, f in enumerate(r["frames"]): pool.append(dict(src=d.name, i=i, f=f, W=r["Warr"][i], C=r["Carr"][i], iou=r["ious"][i]))
    # calibrate drawn -> expected by regression on all pooled frames, slot by slot truth is EXP[i]
    Wp = np.array([p["W"] for p in pool]); Cp = np.array([p["C"] for p in pool]); I = np.array([p["i"] for p in pool])
    ew, ec = A.EXP_W[I], A.EXP_C[I]
    aw, bw = np.polyfit(ew, Wp, 1); ac, bc = np.polyfit(ec, Cp, 1)
    sw = np.std(Wp - (aw * ew + bw)); sc = np.std(Cp - (ac * ec + bc))
    print("pool", len(pool), "fit W", round(aw, 2), "C", round(ac, 2), "resid", round(sw, 3), round(sc, 3))
    cand = []
    for slot in range(8):
        cs = []
        for p in pool:
            cost = ((p["W"] - (aw * A.EXP_W[slot] + bw)) / sw) ** 2 + ((p["C"] - (ac * A.EXP_C[slot] + bc)) / sc) ** 2 + 8 * (1 - p["iou"])
            cs.append((cost, p))
        cs.sort(key=lambda t: t[0]); cand.append(cs[:topk])
    low = [[lower(p["f"])[0] for _, p in c] for c in cand]
    # Viterbi over the 8 slots, wrapping handled by trying each first pick
    best = None
    for s0 in range(topk):
        dp = [{s0: (cand[0][s0][0], None)}]
        for k in range(1, 8):
            cur = {}
            for j in range(topk):
                opts = [(dp[-1][q][0] + lam * mask_dist(low[k - 1][q], low[k][j]) * 10, q) for q in dp[-1]]
                v, q = min(opts); cur[j] = (v + cand[k][j][0], q)
            dp.append(cur)
        for j in dp[-1]:
            tot = dp[-1][j][0] + lam * mask_dist(low[7][j], low[0][s0]) * 10
            if best is None or tot < best[0]: best = (tot, s0, j, dp)
    tot, s0, j, dp = best
    pick = [j]
    for k in range(7, 0, -1): j = dp[k][j][1]; pick.append(j)
    pick = pick[::-1]
    sel = [cand[k][pick[k]][1] for k in range(8)]
    print("picked", [(p["src"], p["i"] + 1) for p in sel])
    frames = [p["f"] for p in sel]
    gm = A.gait_metrics(frames, list(range(1, 9)), False); print({k: gm[k] for k in ("max_step", "glitch", "head_diff", "area_dev", "bob")})
    W_ = max(f.shape[1] for f in frames); H_ = max(f.shape[0] for f in frames)
    gif = []
    for k in range(8):
        im = Image.new("RGBA", (W_ + 4, H_), (60, 60, 70, 255)); fi = Image.fromarray(frames[k], "RGBA")
        im.alpha_composite(fi, ((W_ - fi.width) // 2, H_ - fi.height)); gif.append(im.resize((im.width * 4, im.height * 4), Image.NEAREST).convert("P"))
    gif[0].save(out, save_all=True, append_images=gif[1:], duration=120, loop=0)
    strip = Image.new("RGBA", (8 * (W_ + 3), H_), (70, 70, 80, 255))
    for k, f in enumerate(frames):
        fi = Image.fromarray(f, "RGBA"); strip.alpha_composite(fi, (k * (W_ + 3) + (W_ - fi.width) // 2, H_ - fi.height))
    strip.resize((strip.width * 2, strip.height * 2), Image.NEAREST).save(out.replace(".gif", ".png"))
    return sel

if __name__ == "__main__":
    run()
