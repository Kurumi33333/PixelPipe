"""Public image prompt entry points and dispatch by asset type."""
from __future__ import annotations

from pathlib import Path

from .config import Project
from .prompt_common import (
    CHROMA_NAMES,
    CHROMA_ZH,
    CODE,
    DIRECTIONS,
    DIRECTIONS_ZH,
    HEADER,
    HEADER_ZH,
    REWORK_HINTS,
    Seg,
    explain,
    motion_character_text,
    never_add,
    rework_hints,
    text,
    zh_of,
)
from .prompt_looks import (
    CREATURE_BY_FORM,
    CREATURE_COMMON,
    CREATURE_LIFE_STAGES,
    CREATURE_PARAMS,
    DEFAULT_RATIO,
    HUMAN_AGE_HINT,
    LOOK_KEYS,
    LOOK_PARAMS,
    LOOK_PINS,
    LOOK_UI_HIDDEN,
    creature_default_form,
    creature_look_config,
    creature_variation,
    is_creature,
    pinned_looks,
    roll_variation,
    sheet_character_text,
    variation_text,
)
from .prompt_motion import (
    CLIP_PROMPTS,
    CLIP_ZH,
    ENV_DEFAULT_VIEW,
    POSE_KEY_LINE,
    POSE_KEY_ZH,
    POSE_LEGS_LINE,
    POSE_LEGS_ZH,
    POSE_LINE,
    POSE_RENDER_LINE,
    POSE_RENDER_ZH,
    POSE_ZH,
    PROPORTION_LINE,
    PROPORTION_ZH,
    REFERENCE_LINE,
    REFERENCE_ZH,
    ROW_LINE,
    ROW_ZH,
    _clip,
    build_env,
    build_motion,
    build_pose_still,
    build_video,
    compile_video_prompt,
)
from .prompt_sheet import (
    DIR_NAMES,
    DIR_NAMES_ZH,
    DRAWN_VIEW_ORDER,
    VIEW_ORDER,
    build_candidate_edit,
    build_sheet,
    build_sheet_edit,
    build_views,
    compile_candidate_edit_prompt,
    compile_sheet_edit_prompt,
    compile_sheet_prompt,
)

__all__ = [
    "CHROMA_NAMES",
    "CHROMA_ZH",
    "CLIP_PROMPTS",
    "CLIP_ZH",
    "CODE",
    "CREATURE_BY_FORM",
    "CREATURE_COMMON",
    "CREATURE_LIFE_STAGES",
    "CREATURE_PARAMS",
    "DEFAULT_RATIO",
    "DIRECTIONS",
    "DIRECTIONS_ZH",
    "DIR_NAMES",
    "DIR_NAMES_ZH",
    "ENV_DEFAULT_VIEW",
    "HEADER",
    "HEADER_ZH",
    "HUMAN_AGE_HINT",
    "LOOK_KEYS",
    "LOOK_PARAMS",
    "LOOK_PINS",
    "LOOK_UI_HIDDEN",
    "POSE_KEY_LINE",
    "POSE_KEY_ZH",
    "POSE_LEGS_LINE",
    "POSE_LEGS_ZH",
    "POSE_LINE",
    "POSE_RENDER_LINE",
    "POSE_RENDER_ZH",
    "POSE_ZH",
    "PROPORTION_LINE",
    "PROPORTION_ZH",
    "REFERENCE_LINE",
    "REFERENCE_ZH",
    "REWORK_HINTS",
    "ROW_LINE",
    "ROW_ZH",
    "Seg",
    "VIEW_ORDER",
    "DRAWN_VIEW_ORDER",
    "_clip",
    "build_candidate_edit",
    "build_env",
    "build_motion",
    "build_pose_still",
    "build_prompt",
    "build_sheet",
    "build_sheet_edit",
    "build_video",
    "build_views",
    "compile_candidate_edit_prompt",
    "compile_prompt",
    "compile_sheet_edit_prompt",
    "compile_sheet_prompt",
    "compile_video_prompt",
    "creature_default_form",
    "creature_look_config",
    "creature_variation",
    "explain",
    "is_creature",
    "load_character_file",
    "motion_character_text",
    "never_add",
    "pinned_looks",
    "rework_hints",
    "roll_variation",
    "sheet_character_text",
    "text",
    "variation_text",
    "zh_of",
]


def build_prompt(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None,
                 reference: bool = False, static: bool = False, block_px: int = 6, view: str | None = None,
                 pose_guide: bool = False, pose_steps: list[str] | None = None, pose_legs: bool = False, pose_sides: bool = False,
                 row: tuple[int, int] | None = None) -> list[Seg]:
    if clip.get("view"):   # the four-view set: one prompt for all four view cells
        return build_views(project, character)
    if static:  # one environment prop, no animation (asset class with "static": true)
        return build_env(project, character, avoid, reference, block_px, view)
    if clip.get("pose_still"):
        return build_pose_still(project, character, clip, direction, avoid)
    return build_motion(project, character, clip, direction, avoid, reference, pose_guide, pose_steps, pose_legs, pose_sides, row)


def compile_prompt(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None,
                   reference: bool = False, static: bool = False, block_px: int = 6, view: str | None = None,
                   pose_guide: bool = False, pose_steps: list[str] | None = None, pose_legs: bool = False, pose_sides: bool = False,
                   row: tuple[int, int] | None = None) -> str:
    return text(build_prompt(project, character, clip, direction, avoid, reference, static, block_px, view, pose_guide, pose_steps,
                             pose_legs, pose_sides, row))


def load_character_file(path: Path) -> dict:
    import json

    return json.loads(path.read_text(encoding="utf-8"))


def texture_prompt(material: str, detail: str) -> str:
    return f"""Generate exactly ONE square, opaque, fully tileable game ground albedo texture.
Material family: {material}. Material details (descriptive only): {detail!r}.
The first attached EchoGround tile sets material scale and palette. The second is a
style reference for coarse pixel clusters, density and contrast only. Make an original variant.
Fill the entire 1:1 image edge to edge with a single flat orthographic top-down surface.
Design for a 128 x 128 logical pixel grid. Use crisp, blocky connected 2–5 pixel clusters,
a dense repeating rhythm of small broken motifs, restrained earthy colours and short value ramps.
Use deliberate pixel-art clusters with flat stepped shading. No realistic soil photographs,
PBR scans, gravel microdetail, worn ruts, long streaks or large diffuse patches of light.
Treat the material description as colour and motif input only. Always preserve pixel art.
Vary spacing and orientation locally while keeping coverage and average brightness uniform.
Match left/right and top/bottom seamlessly, including all four corners. No obvious seam,
large focal landmark, repeated stamp grid, empty border, perspective, skyline, lettering,
frame, preview sheet, multiple panels, isolated objects, directional light, cast shadow,
specular shine, gradients, photographic grain, subpixel detail, blur or normal map.
Return just one albedo tile, never a tiled contact sheet."""
