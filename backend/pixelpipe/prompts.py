"""Prompt compilation: tool template + project style + character bible + clip.

Principle 8 (fuzzy guidance, precise gates): prompts carry style words and a few key
features, never pixel numbers. Projects may override a clip's wording with a
`prompt` field in their animation set, and may provide their own template file.
"""
from __future__ import annotations

import re
from pathlib import Path

from .config import Project

HEADER = """Call your built-in image generation tool exactly ONCE, then reply "done" and stop.
The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.
Do NOT run any shell commands, do NOT read, write, copy or move any files."""

DEFAULT_TEMPLATE = """{header}

Image content: a pixel-art sprite sheet for a 2D game.
- Character: {character}. Style: {style_tags}.
- Never add: {forbidden}.
- Animation: {clip_prompt}, {direction}, {frames} frames.{avoid}{view}
- Layout: a strict grid of {cols} columns x {rows} rows, all cells the same size. Frame order left-to-right, top row first. One character per cell, centered, feet on the same baseline in every cell, same size in every cell. Clear empty gap between cells.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.
- Image aspect: landscape, roughly {aspect}.
"""

ENV_TEMPLATE = """{header}

Image content: ONE single environment prop for a 2D game, drawn as true low-resolution pixel art.
- Object: {character}. Style: {style_tags}.
- Never add: {forbidden}.
- Pixel art rules: the picture must look like it was drawn on a small pixel grid and enlarged with nearest-neighbour: every pixel is a clearly visible square block of the same size (each block about {block_px} screen pixels), hard edges, NO anti-aliasing, NO smooth gradients, NO painterly brush texture, NO blur, NO dithering noise. Flat colour regions with one highlight tone and one shadow tone per material, a 1-block dark outline around the whole silhouette, a small limited palette (about 16 colours).
- View: {view_text} The object stands upright; its base is the lowest point.{avoid}{reference}
- Layout: exactly one object, centered, fully inside the image with a wide empty margin on every side, nothing else in the picture. No ground patch, no cast shadow, no grass around the base, no people.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no gradient, no text, no labels, no grid lines, no borders.
- Image aspect: landscape, roughly {aspect}.
"""

ENV_REFERENCE_LINE = "\n- Reference: the attached image is this prop's approved design sheet. Draw exactly this prop (same colours, shapes, proportions); do not copy the sheet's layout."

# Tool-default clip wording (structure only, no numbers). Projects can override.
CLIP_PROMPTS = {
    "idle": "idle loop: subtle breathing, feet stay planted; the last frame flows back into the first",
    "walk": "walk cycle: one even cycle, a full step with each foot, arms swinging alternately, small natural motion; loops seamlessly",
    "run": "run cycle: one even cycle with both legs, arms pumping alternately; loops seamlessly",
    "battle_idle": "battle-ready stance loop: subtle breathing and weight shift; loops seamlessly",
    "attack": "basic attack: wind-up, swing, follow-through, recovery",
    "hurt": "getting hit: flinch back and recover",
    "dash": "quick forward dash",
    "move": "movement loop for a creature: even cycle that loops seamlessly",
}

DIRECTIONS = {
    "s": "facing the viewer (front / south view)",
    "n": "facing away from the viewer (back / north view)",
    "e": "facing right (side view, east)",
    "w": "facing left (side view, west)",
}

CHROMA_NAMES = {"#FF00FF": "magenta", "#00FF00": "green", "#0000FF": "blue"}

# Rework (§21.2 ⑤): reviewer reject tags -> plain-language corrections for the next draw.
REWORK_HINTS = {
    "不顺": "the motion must flow smoothly from frame to frame with no sudden jumps",
    "像踏步": "keep the motion small and natural, no high knee lifts, no marching",
    "半步/单侧": "both sides must move equally: a full step with each foot and both arms swinging",
    "换人了": "every frame must show exactly the same character design",
    "比例不对": "keep the same body proportions as described in every frame",
    "画大了": "draw the character SMALL in its cell: about half the cell height, with wide empty space around it",
    "道具错": "only the items listed for the character, nothing else",
    "有残留": "plain background only, no guide lines, text or leftover marks",
}


def rework_hints(reasons: list[str]) -> list[str]:
    return [REWORK_HINTS[r] for r in dict.fromkeys(reasons) if r in REWORK_HINTS]


def never_add(bible: dict, default: str) -> str:
    """Only what the user typed as the negative prompt; the detailed forbidden list of old Agent drafts is not used."""
    items = [x.strip() for x in re.split(r"[,，" + chr(10) + "]", bible.get("sheet_negative") or "") if x.strip()]
    return ", ".join(items) or default


def motion_character_text(character: dict) -> str:
    """Animation prompts name no design: the attached view is the look. Only the positive prompt, if any, rides along as a hint."""
    return (character["bible"].get("sheet_prompt") or "").strip() or "the character in the reference image"


def character_text(character: dict) -> str:
    """What the animation prompts say about the character: just the world text (or the positive prompt that replaces it).
    The look itself comes from the approved design sheet passed as a reference image, not from per-character detail lists."""
    bible = character["bible"]
    return (bible.get("sheet_prompt") or "").strip() or (bible.get("idea") or "").strip() or bible.get("description") or character["name"]


SHEET_TEMPLATE = """{header}

Image content: a pixel-art character design sheet for a 2D game.
- Character, as the world describes it: {character}
- Style: {style_tags}.{negative}
- Layout: the SAME character four times in one row, evenly spaced, each drawn the same size and standing on one shared baseline in a neutral relaxed pose, in this order, left to right: 1) front view, exactly facing the viewer 2) side view, in profile, facing the LEFT edge of the image 3) side view, in profile, facing the RIGHT edge of the image 4) back view, exactly facing away. Strict views: the body turned exactly to the front, to the side, or to the back, never a three-quarter turn. Draw them as the game's camera sees them.{camera}
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no colour swatches or palette strip, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""


def sheet_character_text(character: dict, source: str = "") -> str:
    """The design sheet is where the look is decided, so it gets only what the world says about the character (or what the user
    typed as the positive prompt), never the detailed design lists: those would make every draw the same."""
    bible = character["bible"]
    if (bible.get("sheet_prompt") or "").strip():
        return bible["sheet_prompt"].strip()
    text = re.sub(r"[（(][a-z0-9_]+(?:/[a-z]+)?[)）]", "", source or "").strip()
    return text or bible.get("idea") or bible.get("description") or character["name"]


def compile_sheet_prompt(project: Project, character: dict, source: str = "") -> str:
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    neg = (character["bible"].get("sheet_negative") or "").strip()
    return SHEET_TEMPLATE.format(
        header=HEADER, character=sheet_character_text(character, source), style_tags=project.style_text,
        negative=(chr(10) + f"- Never add: {neg}.") if neg else "",
        chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}",
        camera=(" Camera: " + project.art["view"]) if project.art.get("view") else "",
    )


REFERENCE_LINE = "\n- Reference: the first attached image is this character's approved reference for the direction you draw (a single still). Draw exactly this character (same colours, outfit, accessories, proportions) turned that way; do not copy its pose or layout."
# The four-view assets (§59.18): each view is redrawn on its own from the approved design sheet. Fixed wording, no character text:
# the sheet is the only source of the look.
VIEW_NAMES = {"s": "front", "n": "back", "e": "side (profile)", "w": "side (profile)"}
VIEW_TEMPLATE = """{header}

Image content: ONE single pixel-art character for a 2D game, redrawn from a reference.
- Reference: the attached image is this character's approved design sheet; it shows the same character in four views. Take the {view_name} view out of it and draw that one view again as a single, clean, full-body character: exactly the same design (face, hair, outfit, carried items, colours, proportions), {direction}. Do not copy the sheet's layout and do not draw any other view.
- Pose: neutral relaxed standing pose, arms down, both feet on one baseline.
- Style: {style_tags}.{negative}{camera}
- Layout: exactly one character, centered, fully inside the image with a wide empty margin on every side (the figure about half of the image height), nothing else in the picture. Large, clearly visible pixel blocks (a low-resolution look), the same pixel size everywhere.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.
- Image aspect: landscape, roughly {aspect}.
"""
POSE_LINE = ("\n- Pose guide: the LAST attached image is a pose guide laid out like the output grid: a grey mannequin in the exact pose of every frame "
             "(same cell, same order). Draw the character in each cell with that cell's pose: the same leg positions (which foot is forward, which is "
             "lifted), the same arm swing, the same height and facing direction. Keep the guide's small amplitude; do not exaggerate. Draw the character exactly as tall as the mannequin (about half of the cell height, wide empty space around it), with large, clearly visible pixel blocks (a low-resolution look), the same size in every cell. The mannequin is "
             "ONLY a pose reference: do not draw it, its grey colour, outline or proportions; replace it completely with the character.")
POSE_LEGS_LINE = ("\n- Leg guide: the LAST attached image is a guide laid out like the output grid. It shows ONLY the two legs and feet (dark and light grey) "
                  "of every frame (same cell, same order). Draw the character's legs and feet exactly like that in each cell: same stride, same foot "
                  "positions, small amplitude. EVERYTHING ABOVE THE HIPS (head, face, hair, beard, shirt, apron, arms) must be the very same drawing in "
                  "every cell, copied from the character reference, facing the same way, with the same width and the same shapes; the arms only swing "
                  "slightly with the steps and the body moves up and down by a pixel. Draw the character about half of the cell height, with large, clearly "
                  "visible pixel blocks, the same size in every cell. The grey legs are ONLY a reference: do not draw them or their grey colour.")
VIDEO_REF_LINE = ("\n- Motion reference: the LAST attached image is a grid of 8 frames cut from a reference video of this character walking (same cells, same order). "
                  "In each cell copy exactly the pose: which leg is forward (the near leg and the far leg), foot positions, how far each arm swings, torso lean. "
                  "The video frames are only a pose reference: they are blurry and their drawing drifts, so for the face, hair, outfit, carried items, proportions, size and the pixel-art "
                  "style always follow the character design sheet, and draw the same character with the same design in every cell. Do not copy the video's rendering.")
ANCHOR_LINE = ("\n- Pixel reference: the second attached image is an approved animation of this same character, enlarged. Draw the character "
               "at that same size, with the same face, hair, outfit details, palette, outline and shading; only the pose and facing change. "
               "Do not copy its pose or layout.")


def compile_prompt(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None,
                   reference: bool = False, static: bool = False, block_px: int = 6, view: str | None = None,
                   anchor: bool = False, pose_guide: bool = False, video_ref: bool = False, pose_steps: list[str] | None = None, pose_legs: bool = False) -> str:
    cols, rows = project.sheet_layout(clip["frames"])
    w, h = project.gen["canvas"]
    if clip.get("view"):   # one still view of the four-view asset set
        key = project.gen["chroma_key"].upper()
        neg = (character["bible"].get("sheet_negative") or "").strip()
        return VIEW_TEMPLATE.format(
            header=HEADER, view_name=VIEW_NAMES[direction], direction=DIRECTIONS[direction], style_tags=project.style_text,
            negative=(chr(10) + f"- Never add: {neg}.") if neg else "",
            camera=(chr(10) + "- Camera: " + project.art["view"]) if project.art.get("view") else "",
            chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")
    if static:  # one environment prop, no animation (asset class with "static": true)
        key = project.gen["chroma_key"].upper()
        bible = character["bible"]
        default_view = "three-quarter top-down view like a classic 16-bit RPG: seen from slightly above, the front face and a little of the roof or crown visible."
        return ENV_TEMPLATE.format(
            header=HEADER, character=character_text(character), style_tags=project.style_text,
            forbidden=never_add(bible, "people, animals, text"),
            view_text=view or project.art.get("env_view") or default_view,
            avoid=("\n- Fix from the last review: " + "; ".join(avoid) + ".") if avoid else "",
            reference=ENV_REFERENCE_LINE if reference else "",
            chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}",
            block_px=block_px)
    tpl_path = project.gen.get("prompt_template")
    template = DEFAULT_TEMPLATE
    if tpl_path and str(tpl_path).endswith(".tpl.md"):
        template = (project.root / tpl_path).read_text(encoding="utf-8")
    key = project.gen["chroma_key"].upper()
    bible = character["bible"]
    return template.format(
        header=HEADER,
        character=motion_character_text(character),
        view=(("\n- Camera: " + project.art["view"]) if project.art.get("view") else "") + (REFERENCE_LINE if reference else "")
        + (ANCHOR_LINE if anchor and reference else "") + (VIDEO_REF_LINE if video_ref else "") + ((POSE_LEGS_LINE if pose_legs else POSE_LINE) if pose_guide else "")
        + (("\n- Pose of each frame (the character's own left and right): " + " ".join(f"Frame {i + 1}: {t}." for i, t in enumerate(pose_steps))) if pose_guide and pose_steps else ""),
        avoid=("\n- Fix from the last review: " + "; ".join(avoid) + ".") if avoid else "",
        style_tags=project.style_text,
        forbidden=never_add(bible, "extra props, extra characters"),
        clip_prompt=clip.get("prompt") or CLIP_PROMPTS.get(clip["clip"], clip["clip"]),
        direction=DIRECTIONS[direction],
        frames=clip["frames"],
        cols=cols, rows=rows,
        chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key,
        aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}",
    )


def _gcd(a: int, b: int) -> int:
    return a if b == 0 else _gcd(b, a % b)


def load_character_file(path: Path) -> dict:
    import json

    return json.loads(path.read_text(encoding="utf-8"))


FLOW_FACING = {
    "e": "in pure side profile, facing right (90 degrees to the camera), walking in place",
    "w": "in pure side profile, facing left (90 degrees to the camera), walking in place",
    "s": "facing the camera (front view), walking in place as if walking towards the camera without getting closer",
    "n": "facing away from the camera (back view), walking in place",
}


def flow_prompt(project: Project, character: dict, clip: dict, direction: str) -> str:
    """Prompt for the video model (Google Flow): the character of the reference image, walking in place on a flat background."""
    bible = character["bible"]
    feats = bible.get("key_features") or []
    carried = bible.get("accessories") or []
    motion = clip.get("prompt") or CLIP_PROMPTS.get(clip["clip"], clip["clip"])
    parts = [
        f"{character['name']}: the character in the reference image, {FLOW_FACING[direction]}. Motion: {motion}.",
        "Keep the character's design identical to the reference image in every frame: same face, hair, clothes, colours, proportions"
        + (f", and {', '.join(feats)}" if feats else "")
        + (f"; carried items stay where they are: {'; '.join(carried)}" if carried else "") + ".",
    ]
    if clip["clip"] in ("walk", "run"):
        parts.append("A natural, even, continuous loop with full steps: the legs swing alternately and cross correctly, the arms swing alternately in opposition to the legs "
                     "(an arm that holds an item still swings with the steps), the body bobs slightly. The torso keeps the same width and shape in every frame and "
                     "never turns away from the chosen view.")
    parts.append("The character stays in the same place in the frame, the full body from head to feet always inside the frame with empty space around it. "
                 "Fixed static camera, no zoom, no pan, no cut, no camera shake. Background: perfectly flat solid pink (the same pink as the reference image), "
                 "no ground, no floor line, no shadow, no gradient, no text. Crisp hard-edged flat shading like pixel art, no motion blur.")
    return " ".join(parts)


FLOW_NEGATIVE = ("camera movement, zoom, turning around, three-quarter view, different view, motion blur, shadow, ground, floor, background scenery, "
                 "extra characters, text, changing clothes, changing face, changing proportions")
