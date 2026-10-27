"""Prompt compilation: tool template + project style + character bible + clip.

Principle 8 (fuzzy guidance, precise gates): prompts carry style words and a few key
features, never pixel numbers. Projects may override a clip's wording with a
`prompt` field in their animation set, and may provide their own template file.
"""
from __future__ import annotations

import random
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

VIEW_ONE_EDIT_TEMPLATE = """{header}

Image content: ONE pixel-art character, a single {view_name} view, redrawn with exactly ONE change.
- Reference: the FIRST attached image is the drawn view. Redraw it identically: same character, same strict {view_name} view, same pose, same size, same pixel grid, same palette. The SECOND attached image is the character's approved design sheet; it is the truth for any detail the change touches.
- The ONE change: {change}. Every other detail stays exactly as in the first image.
- Layout: the figure alone in the middle, about half of the image height, wide empty space around it, standing on a baseline.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""
MOTION_EDIT_TEMPLATE = """{header}

Image content: the same animation frame sheet, redrawn with exactly ONE change.
- Reference: the attached image is the drawn sheet. Keep its grid exactly: the same number of frames in the same cells and order, each frame's pose, position and facing unchanged, the same size, pixel grid and palette.
- The ONE change: {change}. Every other detail of every frame stays exactly as in the reference.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""


GAME_VIEW_TEMPLATE = """{header}

Image content: ONE pixel-art character, redrawn as the game's camera sees it.
- Reference: the FIRST attached image is this character drawn as a flat, straight-on {view_name} view. The SECOND attached image is the character's approved design sheet; it is the truth for any detail the first image hides.
- Redraw exactly the same character: the same face, hair, outfit, carried items, colours, proportions and the same facing ({view_name}), but seen by the game's camera.
- Camera: {camera}
- Facing: the body keeps exactly the facing of the first image. A side view stays a pure side view in profile; do NOT turn the shoulders or hips toward the viewer, only the camera moves up. A front view stays square to the viewer, a back view stays square away from it.
- Proportions are locked: the same head size, the same head-to-body ratio, the same body width, shoulder width and leg length as the first image, the same overall height. Measure it on the first image: the head (hair included) is only about one quarter of the figure's height, the legs about 45%; keep exactly those fractions. Do NOT enlarge the head, do NOT shorten the legs or torso, do NOT make the body wider or chubbier; the figure must look just as slim as in the first image. The camera tilt is mild: it only adds a little of the top of the head and shoulders, it never squashes the body.
- Keep it the same pixel art: the same pixel block size, hard edges, no anti-aliasing, the same small palette and outline style, the same overall size on the image. The camera is raised only about 20 degrees, so just a hint of the top of the head and shoulders shows; the legs stay as long as in the first image. Never a flat side-on drawing.
- Layout: the figure alone in the middle, about half of the image height, wide empty space around it, standing on a baseline.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""


GAME_VIEW_SET_TEMPLATE = """{header}

Image content: ONE pixel-art character shown four times in a row, redrawn as the game's camera sees it.
- Reference: the FIRST attached image is a row of four flat, straight-on views of ONE character, left to right: front, left side, right side, back. The SECOND attached image is the character's approved design sheet; it is the truth for any detail the first image hides.
- Redraw the same row: the same four views in the same order, each the same character with the same face, hair, outfit, carried items, colours and proportions, but seen by the game's camera.
- Camera: {camera}
- Facing: every body keeps exactly the facing it has in the first image. The side views stay pure side views in profile; do NOT turn the shoulders or hips toward the viewer, only the camera moves up. The front view stays square to the viewer, the back view square away from it.
- One character, four views: all four figures are the same height, the same head size, the same head-to-body ratio, body width, shoulder width and leg length as in the first image. The head (hair included) is only about one quarter of the figure's height, the legs about 45%; keep exactly those fractions in all four. Do NOT enlarge the head, shorten the legs or make the body wider or chubbier; every figure stays as slim as in the first image. The camera tilt is mild: it only adds a little of the top of the head and shoulders, it never squashes the body.
- Keep it the same pixel art: the same pixel block size, hard edges, no anti-aliasing, the same small palette and outline style in all four. The camera is raised only about 20 degrees, so just a hint of the top of the head and shoulders shows; the legs stay as long as in the first image. Never a flat side-on drawing.
- Layout: four figures in one row, evenly spaced, each centered in its own quarter of the image, standing on one common baseline, about half of the image height, wide empty space around and between them, none touching or overlapping.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""


def compile_game_view_set_prompt(project: Project) -> str:
    """The four flat views redrawn together in the project's game camera: one picture, cut into four."""
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    return GAME_VIEW_SET_TEMPLATE.format(
        header=HEADER, chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key,
        camera=project.art.get("view") or "three-quarter top-down view like a classic 16-bit RPG: the camera is slightly above the character.",
        aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")


def compile_game_view_prompt(project: Project, direction: str) -> str:
    """The flat view of one direction redrawn in the project's game camera (the step between the four views and the motions)."""
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    return GAME_VIEW_TEMPLATE.format(
        header=HEADER, view_name=DIR_NAMES.get(direction, direction), chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key,
        camera=project.art.get("view") or "three-quarter top-down view like a classic 16-bit RPG: the camera is slightly above the character.",
        aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")


def compile_candidate_edit_prompt(project: Project, change: str, direction: str | None = None) -> str:
    """One change to one picture: a single view cut (`direction` given) or a motion frame sheet."""
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    common = dict(header=HEADER, change=change.strip().rstrip("."), chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key,
                  aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")
    if direction:
        return VIEW_ONE_EDIT_TEMPLATE.format(view_name=DIR_NAMES.get(direction, direction), **common)
    return MOTION_EDIT_TEMPLATE.format(**common)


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
    "道具错": "carry only the items the reference image shows, nothing else",
    "有残留": "plain background only, no guide lines, text or leftover marks",
}


def rework_hints(reasons: list[str]) -> list[str]:
    return [REWORK_HINTS[r] for r in dict.fromkeys(reasons) if r in REWORK_HINTS]


def never_add(bible: dict, default: str) -> str:
    """Only what the user typed as the negative prompt; the detailed forbidden list of old Agent drafts is not used."""
    items = [x.strip() for x in re.split(r"[,，" + chr(10) + "]", bible.get("sheet_negative") or "") if x.strip()]
    return ", ".join(items) or default


def motion_character_text(character: dict) -> str:
    """Animation prompts name no design: the attached view is the only source of the look. The design-sheet prompt is not repeated:
    it would duplicate the picture, and after a sheet edit (a new hair colour, say) the old words would fight the new image."""
    return "the character in the reference image"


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


# The look parameters of a design-sheet draw (handbook §59.32). Each is either locked to one value by the user (bible["look"]) or
# rolled per draw, avoiding what the character's last draws used. Without this the image model returns its one most typical figure
# every time. (key, label, [(value shown in the UI, wording sent to the image model)]); the height of a figure IS its head ratio.
LOOK_PARAMS: list[tuple[str, str, list[tuple[str, str]]]] = [
    ("sex", "性别", [("男", "male"), ("女", "female")]),
    ("age", "年龄", [("少年", "a teenager"), ("青年", "a young adult"), ("中年", "a middle-aged person"), ("老年", "an elderly person")]),
    ("ratio", "头身比", [("2.5 头身", "about 2.5 heads tall, a very big head and tiny limbs"), ("3 头身", "about 3 heads tall, a big head and short limbs"),
                       ("3.5 头身", "about 3.5 heads tall, slightly oversized head"), ("4 头身", "about 4 heads tall"),
                       ("5 头身", "about 5 heads tall, nearly natural proportions"), ("6 头身", "about 6 heads tall, tall and long-legged")]),
    ("build", "体型", [("瘦", "slim"), ("匀称", "average build"), ("壮实", "stocky and sturdy"), ("圆胖", "round and plump")]),
    ("hair_style", "发型", [("短发", "short hair"), ("长发", "long loose hair"), ("马尾", "a ponytail"), ("辫子", "braided hair"), ("卷发", "curly hair"), ("光头", "a shaved head")]),
    ("hair_color", "发色", [("黑", "black"), ("棕", "brown"), ("金", "blond"), ("红", "red"), ("灰白", "grey-white"), ("奇异色", "an unusual colour such as teal or violet")]),
    ("skin", "肤色", [("偏浅", "fair skin"), ("中等", "tan skin"), ("偏深", "dark skin")]),
    ("tone", "主色调", [("绿", "deep green"), ("橙", "rust orange"), ("蓝", "dusty blue"), ("黄", "mustard yellow"), ("紫", "plum purple"), ("红", "dark red"), ("米白", "off-white and tan")]),
    ("outfit", "装束", [("轻甲", "light leather armour"), ("布袍", "a cloth robe"), ("旅行斗篷", "a travelling cloak over plain clothes"), ("工匠围裙", "a craftsman's apron"), ("猎人皮甲", "hunter's hide gear")]),
    ("carry", "随身物", [("背包", "a large backpack"), ("长剑", "a longsword"), ("弓", "a bow and quiver"), ("法杖", "a wooden staff"), ("提灯", "a hand lantern"),
                       ("书", "a book or scroll"), ("锤", "a hammer"), ("匕首", "a dagger"), ("空手", "empty hands, nothing carried")]),
    ("face", "面部特征", [("胡子", "a beard"), ("疤痕", "a facial scar"), ("眼镜", "round glasses"), ("无特别", "a plain face")]),
]
LOOK_KEYS = [k for k, _, _ in LOOK_PARAMS]
_EN = {k: dict(opts) for k, _, opts in LOOK_PARAMS}


# What the world's own description of a character already pins down. Rolling such a parameter would contradict the text (a
# "少女" drawn as an old man, a smith without any craftsman's gear), so the draw leaves it to the description. Keywords, not parsing:
# a miss only means that parameter is rolled as before.
LOOK_PINS: dict[str, str] = {
    "sex": r"少女|女|姑娘|母|she|female|男|少年|父|he|male|man|boy",
    "age": r"少女|少年|孩|童|青年|中年|老|长者|teen|young|elder|child",
    "build": r"瘦|胖|壮|魁|矮|高大|slim|stocky|plump",
    "hair_style": r"长发|短发|马尾|辫|卷发|光头|秃",
    "hair_color": r"[金黑棕红银白灰紫青蓝绿]发|发色",
    "outfit": r"铠|甲|袍|斗篷|披风|围裙|装束|服|衣|armou?r|robe|cloak|apron",
    "carry": r"剑|杖|弓|锤|匕首|书|灯|背包|持|携|握|sword|staff|bow|hammer|lantern",
    "face": r"胡|疤|眼镜|beard|scar|glasses",
}


def pinned_looks(text: str) -> set[str]:
    """The look parameters the world text already decides (see LOOK_PINS)."""
    return {k for k, pat in LOOK_PINS.items() if re.search(pat, text or "", re.I)}


def roll_variation(rng: random.Random, avoid: list[dict] | None = None, locked: dict | None = None, skip: set[str] | None = None) -> dict:
    """The look of one draw, {param: UI value}. A locked parameter keeps the user's value; the others are rolled, skipping what
    the character's last draws used, so consecutive draws cannot land on the same sex / hair / colour by chance. `skip` names
    parameters left out of the draw altogether (the world text decides them); a locked one is still kept."""
    out = {}
    for key, _, options in LOOK_PARAMS:
        fixed = (locked or {}).get(key)
        if key in (skip or ()) and fixed not in _EN[key]:
            continue
        if fixed in _EN[key]:
            out[key] = fixed
            continue
        names = [n for n, _ in options]
        used = {v.get(key) for v in (avoid or [])[-min(3, len(names) - 1):]}   # always leaves at least one option
        out[key] = rng.choice([n for n in names if n not in used] or names)
    return out


def variation_text(v: dict) -> str:
    return ", ".join(_EN[k][v[k]] for k in LOOK_KEYS if v.get(k) in _EN[k])


def compile_sheet_prompt(project: Project, character: dict, source: str = "", variation: str = "") -> str:
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    neg = (character["bible"].get("sheet_negative") or "").strip()
    return SHEET_TEMPLATE.format(
        header=HEADER, character=sheet_character_text(character, source) + (f" This draw MUST clearly look like: {variation}." if variation else ""), style_tags=project.style_look,
        negative=(chr(10) + f"- Never add: {neg}.") if neg else "",
        chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}",
        camera=(" Camera: " + project.art["view"]) if project.art.get("view") else "",
    )


# One change to an approved design sheet, drawn in a fresh session with the sheet as the only reference (handbook §59.37): the
# rest of the figure is asked to stay as it is, so a hair colour or a carried item can change without a new character.
SHEET_EDIT_TEMPLATE = """{header}

Image content: the same pixel-art character design sheet, redrawn with exactly ONE change.
- Reference: the attached image is the approved design sheet. Draw exactly the same character four times in one row in the same order (front, side facing the LEFT edge, side facing the RIGHT edge, back), the same size, the same pixel grid and pixel size, the same palette, the same clothes, props and proportions on one shared baseline.
- The ONE change: {change}. Every other detail stays exactly as in the reference.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no text, no labels, no colour swatches, no frame, no grid lines.
- Image aspect: landscape, roughly {aspect}.
"""


def compile_sheet_edit_prompt(project: Project, change: str) -> str:
    w, h = project.gen["canvas"]
    key = project.gen["chroma_key"].upper()
    return SHEET_EDIT_TEMPLATE.format(header=HEADER, change=change.strip().rstrip("."), chroma_name=CHROMA_NAMES.get(key, "flat"),
                                      chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")


REFERENCE_LINE = "\n- Reference: the first attached image is this character's approved reference for the direction you draw (a single still). Draw exactly this character (same colours, outfit, accessories, proportions) turned that way; do not copy its pose or layout."
# The four-view assets (§59.18, §59.20): one draw redraws all four views from the approved design sheet in one row, then the
# image is cut into the four view cells. Fixed wording, no character text: the sheet is the only source of the look.
DIR_NAMES = {"s": "front", "n": "back", "e": "side (facing the RIGHT edge)", "w": "side (facing the LEFT edge)"}
VIEW_ORDER = ["s", "w", "e", "n"]   # left to right in the drawn row (the same order as the design sheet)
VIEW_TEMPLATE = """{header}

Image content: the four views of ONE pixel-art character for a 2D game, redrawn clean from a reference.
- Reference: the attached image is this character's approved design sheet. Draw exactly the same character (face, hair, outfit, carried items, colours, proportions) four times in one row, in this order, left to right: 1) front view, exactly facing the viewer 2) side view, in profile, facing the LEFT edge of the image 3) side view, in profile, facing the RIGHT edge of the image 4) back view, exactly facing away. Strict views, never a three-quarter turn.
- Pose: the same neutral relaxed standing pose in every view, arms down, both feet on one shared baseline; all four exactly the same height.
- Style: {style_tags}.{negative}{camera}
- Layout: the four figures evenly spaced with wide empty space between and around them, each about half of the image height, nothing else in the picture. Large, clearly visible pixel blocks (a low-resolution look), the same pixel size in all four.
- Background: solid flat {chroma_name} {chroma_hex} everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.
- Image aspect: landscape, roughly {aspect}.
"""
POSE_LINE = ("\n- Pose guide: the LAST attached image is a pose guide laid out like the output grid: a grey mannequin in the exact pose of every frame "
             "(same cell, same order). Draw the character in each cell with that cell's pose: the same leg positions (which foot is forward, which is "
             "lifted), the same arm swing, the same height and facing direction. Keep the guide's small amplitude; do not exaggerate. Draw the character exactly as tall as the mannequin (about half of the cell height, wide empty space around it), with large, clearly visible pixel blocks (a low-resolution look), the same size in every cell. The mannequin is "
             "ONLY a pose reference: do not draw it, its grey colour, outline or proportions; replace it completely with the character.")
PROPORTION_LINE = ("\n- Proportions: draw the figure as slim and tall as the character in the reference image, with the same body proportions: about 7.5 heads tall, narrow shoulders and a narrow torso, "
                   "legs about half of the height. Keep the body width relative to the height exactly as in the reference; do not make the figure wider, shorter or rounder (no chibi, no stocky look).")
POSE_LEGS_LINE = ("\n- Leg guide: the LAST attached image is a guide laid out like the output grid. It shows ONLY the two legs and feet (dark and light grey) "
                  "of every frame (same cell, same order). Draw the character's legs and feet exactly like that in each cell: same stride, same foot "
                  "positions, small amplitude. EVERYTHING ABOVE THE HIPS (the whole upper body, head and arms included) must be the very same drawing in "
                  "every cell, copied from the character reference, facing the same way, with the same width and the same shapes; the arms only swing "
                  "slightly with the steps and the body moves up and down by a pixel. Draw the character about half of the cell height, with large, clearly "
                  "visible pixel blocks, the same size in every cell. The grey legs are ONLY a reference: do not draw them or their grey colour.")

def compile_prompt(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None,
                   reference: bool = False, static: bool = False, block_px: int = 6, view: str | None = None,
                   pose_guide: bool = False, pose_steps: list[str] | None = None, pose_legs: bool = False, proportion: bool = False) -> str:
    cols, rows = project.sheet_layout(clip["frames"])
    w, h = project.gen["canvas"]
    if clip.get("view"):   # the four-view set: one prompt for all four view cells
        key = project.gen["chroma_key"].upper()
        neg = (character["bible"].get("sheet_negative") or "").strip()
        return VIEW_TEMPLATE.format(
            header=HEADER, style_tags=project.style_text,
            negative=(chr(10) + f"- Never add: {neg}.") if neg else "",
            camera=(chr(10) + "- Camera: " + project.art["view"]) if project.art.get("view") else "",
            chroma_name=CHROMA_NAMES.get(key, "flat"), chroma_hex=key, aspect=f"{w // _gcd(w, h)}:{h // _gcd(w, h)}")
    if static:  # one environment prop, no animation (asset class with "static": true)
        key = project.gen["chroma_key"].upper()
        bible = character["bible"]
        default_view = "three-quarter top-down view like a classic 16-bit RPG: seen from slightly above, the front face and a little of the roof or crown visible."
        return ENV_TEMPLATE.format(
            header=HEADER, character=(character["bible"].get("sheet_prompt") or "").strip() or "the prop in the reference image", style_tags=project.style_text,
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
        + (PROPORTION_LINE if proportion else "")
        + ((POSE_LEGS_LINE if pose_legs else POSE_LINE) if pose_guide else "")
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
