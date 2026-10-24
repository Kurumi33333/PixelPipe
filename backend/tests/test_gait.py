"""G8 gait gate on a synthetic walker: clean loops pass, each injected defect is caught."""
import numpy as np

from pixelpipe.imaging.gait import g8_gait


def walker(phase: float, h: int = 60, w: int = 40, head_dx: int = 0) -> np.ndarray:
    f = np.zeros((h + 4, w, 4), np.uint8)

    def box(y0, y1, x0, x1, col):
        f[y0:y1, x0:x1] = (*col, 255)
    box(2, 16, 14 + head_dx, 26 + head_dx, (230, 190, 150))      # head
    box(16, 36, 12, 28, (60, 90, 160))                            # torso
    s = int(round(np.sin(phase) * 2))
    box(36, h + 2, 12 + s, 18 + s, (80, 50, 30))                  # legs swing in opposite directions
    box(36, h + 2, 22 - s, 28 - s, (80, 50, 30))
    box(18, 32, 6 - s // 2, 10 - s // 2, (230, 190, 150))         # arms
    box(18, 32, 30 + s // 2, 34 + s // 2, (230, 190, 150))
    return f


CFG = {"gait_bands": {"glitch": (1.8, 3.0)}}   # the quantised stick figure has mirror-image frames either side of the passing pose


def loop(n=8):
    return [walker(2 * np.pi * i / n) for i in range(n)]


def test_clean_walk_passes():
    v, d = g8_gait(loop(), list(range(1, 9)), False, CFG)
    assert v == "pass", d


def test_frame_of_another_character_fails():
    fr = loop(); fr[3] = np.roll(walker(1.0, h=48, w=40), 6, axis=1)
    v, d = g8_gait(fr, list(range(1, 9)), False, CFG)
    assert v == "fail" and ("area_dev" in d["fails"] or "head_diff" in d["fails"]), d


def test_vanished_limb_fails():
    fr = loop(); fr[5][36:, 10:20] = 0
    v, d = g8_gait(fr, list(range(1, 9)), False, CFG)
    assert v == "fail" and "area_dev" in d["fails"], d


def test_head_jump_fails():
    fr = loop(); fr[2][6:] = fr[2][:-6].copy(); fr[2][:6] = 0
    v, d = g8_gait(fr, list(range(1, 9)), False, CFG)
    assert v != "pass" and "bob_jump" in d["fails"] + d["warns"], d


def test_frozen_legs_fail():
    fr = [walker(0.0)] * 8
    v, d = g8_gait(fr, list(range(1, 9)), False, CFG)
    assert v == "fail" and "leg_amp" in d["fails"], d


def test_idle_profile_ignores_leg_amplitude():
    v, d = g8_gait([walker(0.0)] * 6, list(range(1, 7)), True, CFG, locomotion=False)
    assert "leg_amp" not in d["fails"], d


def test_nanobanana_usage_counts_windows(tmp_path, monkeypatch):
    import json
    from datetime import datetime, timedelta, timezone

    from pixelpipe import nanobanana

    log = tmp_path / "u.jsonl"
    now = datetime.now(timezone.utc)
    rows = [{"at": (now - timedelta(hours=1)).isoformat(), "images": 1, "elapsed_s": 100, "tokens": 5},
            {"at": (now - timedelta(days=2)).isoformat(), "images": 2, "elapsed_s": 200, "tokens": 7}]
    log.write_text("\n".join(json.dumps(r) for r in rows), encoding="utf-8")
    monkeypatch.setattr(nanobanana, "USAGE_LOG", log)
    u = nanobanana.usage()
    assert u["five_hour"]["images"] == 1 and u["weekly"]["images"] == 3 and u["avg_s"] == 150
