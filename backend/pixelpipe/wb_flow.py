"""Motion reference from a Google Flow video: first frame, prompt info, import as 8-frame reference or direct candidate.

Mixed into Workbench; uses `self.p`, `self.db` and the Workbench methods it calls.
"""
from __future__ import annotations

from pathlib import Path

from PIL import Image

from .prompts import FLOW_NEGATIVE, flow_prompt


class FlowMixin:
    # --- motion reference video (Google Flow) -------------------------------------------------------------
    def video_ref_path(self, spec_id: int) -> Path:
        return self.p.root / "videos" / f"spec_{spec_id}_ref.png"

    def flow_info(self, spec_id: int) -> dict:
        s = self.spec(spec_id)
        ch = self.character(s["character_id"])
        base = f"/api/projects/{self.p.id}/specs/{spec_id}"
        return {"prompt": flow_prompt(self.p, ch, s["clip_def"], s["direction"]), "negative": FLOW_NEGATIVE,
                "ref_image": f"{base}/flow_ref.png", "sheet_image": f"{base}/flow_sheet.png",
                "video_ref": f"{base}/video_ref.png" if s["video_ref"] else None}

    def flow_first_frame(self, spec_id: int) -> Image.Image:
        from .imaging.videoref import character_first_frame

        s = self.spec(spec_id)
        ref = self._sheet_ref(s["character_id"])
        if ref is None:
            raise ValueError("the character has no approved design sheet yet")
        return character_first_frame(ref, s["direction"], self.p.chroma_rgb())

    def import_video(self, spec_id: int, video: Path, direct: bool = False) -> dict:
        """Cut the walk cycle out of a generated video into a reference grid for this spec; optionally also make a candidate straight from it."""
        from .imaging.videoref import extract_reference

        s = self.spec(spec_id)
        cols, rows = self.p.sheet_layout(s["clip_def"]["frames"])
        grid, info = extract_reference(video, s["clip_def"]["frames"], tuple(self.p.gen["canvas"]), cols, rows)
        if s["direction"] == "w":   # reference videos are made facing right: mirror every cell
            cw, chh = grid.width // cols, grid.height // rows
            out = grid.copy()
            for r in range(rows):
                for c in range(cols):
                    box = (c * cw, r * chh, (c + 1) * cw, (r + 1) * chh)
                    out.paste(grid.crop(box).transpose(Image.FLIP_LEFT_RIGHT), box)
            grid = out
        dst = self.video_ref_path(spec_id)
        dst.parent.mkdir(parents=True, exist_ok=True)
        grid.save(dst)
        cand = self.import_raw(spec_id, dst) if direct else None
        return {"video_ref": f"/api/projects/{self.p.id}/specs/{spec_id}/video_ref.png", "candidate": cand, **info}

