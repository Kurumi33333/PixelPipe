"""The prompt book: every text sent to an image or video model is built here, and nowhere else (handbook §135, §136).

Each prompt is a list of segments; a segment is one part of the prompt with its English text (what is sent), a Chinese reading of
it and where its wording comes from, so the prompt-book page can show and explain exactly what a draw sends.

Rule 1: the look of a character comes ONLY from its reference image. Once a design sheet or an approved view exists, prompts say what
to draw (task, layout, view, camera, motion, background), never what the character looks like. Only the design sheet, which has no
reference yet, describes a look.
Rule 2 (principle 8, fuzzy guidance, precise gates): prompts carry words, not pixel numbers; numbers are checked by the gates.
The one exception is the environment-prop template's block size, which props need to come out as low-resolution pixel art.
"""
from __future__ import annotations

import random
import re
from pathlib import Path
from typing import NamedTuple

from .config import Project


class Seg(NamedTuple):
    key: str      # stable id of the part
    title: str    # what this part is for (Chinese)
    en: str       # the text sent (one or more lines)
    zh: str       # a Chinese reading of it
    source: str   # where its wording comes from (Chinese)


def text(segs: list[Seg]) -> str:
    """The prompt as sent: the agent header, a blank line, then the parts one per line (the image tool gets what follows the header)."""
    head, body = segs[0], [s for s in segs[1:] if s.en]
    return head.en + "\n\n" + "\n".join(s.en for s in body) + "\n" if head.key == "header" else "\n".join(s.en for s in segs if s.en) + "\n"


def explain(segs: list[Seg]) -> list[dict]:
    return [s._asdict() for s in segs if s.en]


CODE = "代码模板（prompts.py）"

HEADER = """Call your built-in image generation tool exactly ONCE, then reply "done" and stop.
The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.
Do NOT run any shell commands, do NOT read, write, copy or move any files."""
HEADER_ZH = "调用一次内置生图工具后回复 done 并停止；不要重试，不要运行命令或读写文件。（给 Codex 的指令，不进生图工具；Nano Banana 不发送这段）"


def _header() -> Seg:
    return Seg("header", "给 Agent 的指令", HEADER, HEADER_ZH, CODE)


CHROMA_NAMES = {"#FF00FF": "magenta", "#00FF00": "green", "#0000FF": "blue"}
CHROMA_ZH = {"magenta": "品红", "green": "绿", "blue": "蓝", "flat": "纯"}


def _chroma(project: Project) -> tuple[str, str, str]:
    key = project.gen["chroma_key"].upper()
    name = CHROMA_NAMES.get(key, "flat")
    return name, key, CHROMA_ZH[name]


def _aspect(project: Project) -> str:
    w, h = project.gen["canvas"]
    return f"{w // _gcd(w, h)}:{h // _gcd(w, h)}"


def _aspect_seg(project: Project) -> Seg:
    a = _aspect(project)
    return Seg("aspect", "画幅", f"- Image aspect: landscape, roughly {a}.", f"画幅：横版，约 {a}。", "project.json generation.canvas")


# Tool-default clip wording (structure only, no numbers). Projects can override with a `prompt` field in the animation set.
CLIP_PROMPTS = {
    "idle": "idle loop: subtle breathing, feet stay planted; the last frame flows back into the first",
    "walk": "walk cycle: one even cycle, a full step with each foot, arms swinging alternately, small natural motion; loops seamlessly",
    "run": "run cycle: one even cycle with both legs, arms pumping alternately; loops seamlessly",
    "stance": "battle-ready stance: feet apart, knees slightly bent, weight forward, guard raised (anything the character carries held ready)",
    "battle_idle": "battle-ready stance loop: hold the stance, only subtle breathing and a slight weight shift, never relaxing out of it; loops seamlessly",
    "attack": "basic attack with what the character already holds (bare-handed: a punch), never adding a weapon: wind-up, strike, follow-through, back to the starting stance",
    "hurt": "getting hit: flinch back and recover",
    "dash": "quick evasive roll forward, tucking low and coming back up into the starting stance",
    "cast": "quick spell cast with an open hand, no chant: gather, thrust the hand forward to release, settle back into the starting stance; never adding a weapon or staff, and no glow, projectile or effect (spell effects are separate assets)",
    "charge": "holding a charged spell: hand held forward, body braced and steady, only a slight tremble and breath; no glow or effect; loops seamlessly",
    "interact": "reaching out to interact with something in front: lean in, reach with one hand, take or touch it, straighten back up",
    "move": "movement loop for a creature: even cycle that loops seamlessly",
}
CLIP_ZH = {
    "idle": "待机循环：轻微呼吸，双脚不动；最后一帧自然接回第一帧",
    "walk": "行走循环：一个均匀的周期，两只脚各迈一步，双臂交替摆动，动作小而自然；无缝循环",
    "run": "跑步循环：一个均匀的周期，双腿都跑到，双臂交替摆动；无缝循环",
    "stance": "战斗架势：两脚分开、膝盖微屈、重心前倾、举起防守（随身带的东西握在手里备战）",
    "battle_idle": "战斗待机循环：保持架势，只有轻微呼吸和重心移动，不放松回站姿；无缝循环",
    "attack": "普通攻击：用角色手里本来就有的东西（空手就出拳），不添武器；蓄力、出手、收势、回到起始架势",
    "hurt": "受击：向后一缩再恢复",
    "dash": "闪避：向前快速翻滚，压低身体，再起身回到起始架势",
    "cast": "快速施法：张开的手，不吟唱；聚力、手向前一推释放、收回到起始架势；不添武器或法杖，不画光效、弹体或特效（魔法特效是单独的素材）",
    "charge": "蓄力维持：手向前举，身体稳住，只有轻微颤动和呼吸；不画光效；无缝循环",
    "interact": "互动：俯身向前，伸出一只手拿起或触碰东西，再直起身",
    "move": "生物移动循环：均匀、无缝循环",
}


def _clip(clip: dict) -> tuple[str, str, str]:
    if clip.get("prompt"):
        en, zh, src = clip["prompt"], clip["prompt"], f"project.json 动作集里 {clip['clip']} 的 prompt（项目覆盖）"
    else:
        name = clip.get("base") or clip["clip"]
        en, zh, src = CLIP_PROMPTS.get(name, name), CLIP_ZH.get(name, name), "代码默认动作文字（CLIP_PROMPTS）"
    if clip.get("grip_line"):   # §165: the grip class says what is in the hands
        en, zh, src = f"{en}. {clip['grip_line']}", f"{zh}。{clip.get('grip_zh') or clip['grip_line']}", f"{src} + 握法大类 {clip['grip']}"
    return en, zh, src


DIRECTIONS = {
    "s": "facing the viewer (front / south view)",
    "n": "facing away from the viewer (back / north view)",
    "e": "facing right (side view, east)",
    "w": "facing left (side view, west)",
}
DIRECTIONS_ZH = {"s": "面朝观众（正面 / 南）", "n": "背对观众（背面 / 北）", "e": "面朝右（侧面 / 东）", "w": "面朝左（侧面 / 西）"}

# Rework (§21.2 ⑤): reviewer reject tags -> plain-language corrections for the next draw.
REWORK_HINTS = {
    "不顺": "the motion must flow smoothly from frame to frame with no sudden jumps",
    "像踏步": "keep the motion small and natural, no high knee lifts, no marching",
    "半步/单侧": "both sides must move equally: a full step with each foot and both arms swinging",
    "换人了": "every frame must show exactly the same character design",
    "比例不对": "keep the reference character's body proportions in every frame",
    "画大了": "keep the whole character inside its cell with a clear empty margin; do not change its proportions",
    "道具错": "carry only the items the reference image shows, nothing else",
    "有残留": "plain background only, no guide lines, text or leftover marks",
}
_HINT_TAG = {v: k for k, v in REWORK_HINTS.items()}


def rework_hints(reasons: list[str]) -> list[str]:
    return [REWORK_HINTS[r] for r in dict.fromkeys(reasons) if r in REWORK_HINTS]


def _avoid(avoid: list[str] | None) -> Seg:
    if not avoid:
        return Seg("avoid", "返工修正", "", "", "")
    zh = "；".join(f"「{_HINT_TAG[a]}」" if a in _HINT_TAG else a for a in avoid)
    return Seg("avoid", "返工修正", "- Fix from the last review: " + "; ".join(avoid) + ".", f"按上次驳回的理由修正：{zh}。",
               "审核时驳回的标签（REWORK_HINTS）")


def never_add(bible: dict, default: str) -> str:
    """Only what the user typed as the negative prompt; the detailed forbidden list of old Agent drafts is not used."""
    items = [x.strip() for x in re.split(r"[,，" + chr(10) + "]", bible.get("sheet_negative") or "") if x.strip()]
    return ", ".join(items) or default


def _negative(character: dict) -> Seg:
    neg = (character["bible"].get("sheet_negative") or "").strip()
    return Seg("negative", "负向提示", f"- Never add: {neg}." if neg else "", f"不要画：{neg}。" if neg else "", "角色档案：负向提示（用户填写）")


def _camera(project: Project, inline: bool = False) -> Seg:
    v = project.art.get("view")
    if not v:
        return Seg("camera", "镜头", "", "", "")
    return Seg("camera", "镜头", (" Camera: " if inline else "- Camera: ") + v, f"镜头：{v}", "project.json art.view")


def _style(project: Project, look: bool = False) -> tuple[str, str]:
    return (project.style_look, "project.json art.style_tags + 世界观画风总结（local/art_style.json）") if look else (
        project.style_text, "project.json art.style_tags")


def _background(project: Project, extra_en: str = "", extra_zh: str = "") -> Seg:
    name, key, zh = _chroma(project)
    return Seg("background", "背景", f"- Background: solid flat {name} {key} everywhere{extra_en}",
               f"背景：整张纯{zh}色 {key}{extra_zh}", "project.json generation.chroma_key")


def motion_character_text(character: dict) -> str:
    """Animation prompts name no design: the attached view is the only source of the look. The design-sheet prompt is not repeated:
    it would duplicate the picture, and after a sheet edit (a new hair colour, say) the old words would fight the new image."""
    return "the character in the reference image"


# --- design sheet: the only prompt that describes a look (there is no reference yet) -----------------------------------------
def sheet_character_text(character: dict, source: str = "") -> str:
    """The design sheet is where the look is decided, so it gets only what the world says about the character (or what the user
    typed as the positive prompt), never the detailed design lists: those would make every draw the same."""
    bible = character["bible"]
    if (bible.get("sheet_prompt") or "").strip():
        return bible["sheet_prompt"].strip()
    text_ = re.sub(r"[（(][a-z0-9_]+(?:/[a-z]+)?[)）]", "", source or "").strip()
    return text_ or bible.get("idea") or bible.get("description") or character["name"]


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
    "sex": r"少女|女|姑娘|母|she|female|男|少年|父|he|male|man|boy",
    "age": r"少女|少年|孩|童|青年|中年|老|长者|teen|young|elder|child",
    "build": r"瘦|胖|壮|魁|矮|高大|slim|stocky|plump",
    "hair_style": r"长发|短发|马尾|辫|卷发|光头|秃",
    "hair_color": r"[金黑棕红银白灰紫青蓝绿]发|发色",
    "outfit": r"铠|甲|袍|斗篷|披风|围裙|装束|服|衣|armou?r|robe|cloak|apron",
    "carry": r"剑|杖|弓|锤|匕首|书|灯|背包|持|携|握|sword|staff|bow|hammer|lantern",
    "face": r"胡|疤|眼镜|beard|scar|glasses",
}


def pinned_looks(text_: str) -> set[str]:
    """The look parameters the world text already decides (see LOOK_PINS)."""
    return {k for k, pat in LOOK_PINS.items() if re.search(pat, text_ or "", re.I)}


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


def _variation_zh(variation: str) -> str:
    zh = variation
    for key, label, options in LOOK_PARAMS:
        for ui, en in sorted(options, key=lambda o: -len(o[1])):
            zh = zh.replace(en, f"{label}·{ui}")
    return zh.replace(", ", "，")


def build_sheet(project: Project, character: dict, source: str = "", variation: str = "") -> list[Seg]:
    who = sheet_character_text(character, source)
    typed = bool((character["bible"].get("sheet_prompt") or "").strip())
    style, style_src = _style(project, look=True)
    cam = _camera(project, inline=True)
    name, key, czh = _chroma(project)
    var_en = f" This draw MUST clearly look like: {variation}." if variation else ""
    return [
        _header(),
        Seg("task", "画什么", "Image content: a pixel-art character design sheet for a 2D game.", "画一张 2D 游戏用的像素风角色设计稿。", CODE),
        Seg("character", "角色（长相只在这里描述）", f"- Character, as the world describes it: {who}{var_en}",
            f"角色（世界观里的描述）：{who}" + (f" 这一张必须明显是：{_variation_zh(variation)}。" if variation else ""),
            ("角色档案：正向提示（用户填写）" if typed else "资产清单里这个角色的原文") + ("；外观参数（锁定的 + 每次抽卡随机的）" if variation else "")),
        Seg("style", "画风", f"- Style: {style}.", f"画风：{style}", style_src),
        _negative(character),
        Seg("layout", "版式", "- Layout: the SAME character four times in one row, evenly spaced, each drawn the same size and standing on one shared "
            "baseline in a neutral relaxed pose, in this order, left to right: 1) front view, exactly facing the viewer 2) side view, in profile, "
            "facing the LEFT edge of the image 3) side view, in profile, facing the RIGHT edge of the image 4) back view, exactly facing away. "
            "Strict views: the body turned exactly to the front, to the side, or to the back, never a three-quarter turn. Draw them as the game's "
            "camera sees them." + cam.en,
            "版式：同一个角色一排画四次，间距均匀、大小一样、站在同一条基线上、自然放松站姿，从左到右：正面、侧面朝左、侧面朝右、背面。"
            "必须是正视角，不要四分之三侧身。按游戏镜头的视角画。" + (cam.zh if cam.en else ""), CODE + (" + project.json art.view" if cam.en else "")),
        Seg("background", "背景", f"- Background: solid flat {name} {key} everywhere, no text, no labels, no colour swatches or palette strip, no frame, no grid lines.",
            f"背景：整张纯{czh}色 {key}，不要文字、标注、色板条、边框或网格线。", "project.json generation.chroma_key"),
        _aspect_seg(project),
    ]


def compile_sheet_prompt(project: Project, character: dict, source: str = "", variation: str = "") -> str:
    return text(build_sheet(project, character, source, variation))


# One change to an approved design sheet, drawn in a fresh session with the sheet as the only reference (handbook §59.37): the
# rest of the figure is asked to stay as it is, so a hair colour or a carried item can change without a new character.
def build_sheet_edit(project: Project, change: str) -> list[Seg]:
    c = change.strip().rstrip(".")
    name, key, czh = _chroma(project)
    return [
        _header(),
        Seg("task", "画什么", "Image content: the same pixel-art character design sheet, redrawn with exactly ONE change.", "把同一张设计稿重画一遍，只改一处。", CODE),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is the approved design sheet. Draw exactly the same character four times in one row in the "
            "same order (front, side facing the LEFT edge, side facing the RIGHT edge, back), the same size, the same pixel grid and pixel size, the same "
            "palette, the same clothes, props and proportions on one shared baseline.",
            "参考图：附上的是已采用的设计稿。原样画同一个角色，顺序、大小、像素格、配色、衣服道具和比例都不变。", CODE),
        Seg("change", "要改的那一处", f"- The ONE change: {c}. Every other detail stays exactly as in the reference.", f"只改：{c}。其余一律和参考图一样。", "你在「改一处」里写的话"),
        _background(project, ", no text, no labels, no colour swatches, no frame, no grid lines.", "，不要文字、标注、色板、边框或网格线。"),
        _aspect_seg(project),
    ]


def compile_sheet_edit_prompt(project: Project, change: str) -> str:
    return text(build_sheet_edit(project, change))


# --- the four views (§59.18, §59.20): redrawn from the design sheet in one row, then cut apart. No character text. -------------
DIR_NAMES = {"s": "front", "n": "back", "e": "side (facing the RIGHT edge)", "w": "side (facing the LEFT edge)"}
DIR_NAMES_ZH = {"s": "正面", "n": "背面", "e": "侧面（朝右）", "w": "侧面（朝左）"}
VIEW_ORDER = ["s", "w", "e", "n"]   # left to right in the drawn row (the same order as the design sheet)


def build_views(project: Project, character: dict) -> list[Seg]:
    style, style_src = _style(project)
    return [
        _header(),
        Seg("task", "画什么", "Image content: the four views of ONE pixel-art character for a 2D game, redrawn clean from a reference.",
            "按参考图把一个像素角色的四个朝向干净地重画一遍。", CODE),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is this character's approved design sheet. Draw exactly the same character (face, hair, "
            "outfit, carried items, colours, proportions) four times in one row, in this order, left to right: 1) front view, exactly facing the viewer "
            "2) side view, in profile, facing the LEFT edge of the image 3) side view, in profile, facing the RIGHT edge of the image 4) back view, exactly "
            "facing away. Strict views, never a three-quarter turn.",
            "参考图：附上的是已采用的设计稿。原样画这个角色（脸、头发、衣服、随身物、配色、比例都照参考图），一排四个：正面、侧面朝左、侧面朝右、背面。必须是正视角。", CODE),
        Seg("pose", "姿势", "- Pose: the same neutral relaxed standing pose in every view, arms down, both feet on one shared baseline; all four exactly the same height.",
            "姿势：四个都是同样的自然站姿，手臂下垂，双脚在同一条基线上，四个一样高。", CODE),
        Seg("style", "画风", f"- Style: {style}.", f"画风：{style}", style_src),
        _negative(character),
        _camera(project),
        Seg("layout", "版式", "- Layout: the four figures evenly spaced with wide empty space between and around them, each about half of the image height, nothing "
            "else in the picture. Large, clearly visible pixel blocks (a low-resolution look), the same pixel size in all four.",
            "版式：四个人均匀排开，四周留足空白，每个约占画面一半高，画面里没有别的东西。像素块要大而清楚（低分辨率的样子），四个的像素大小一致。", CODE),
        _background(project, ", no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.", "，不要渐变、地面阴影、文字、标注、网格线或边框。"),
        _aspect_seg(project),
    ]


# --- one change to one picture: a single view cut or a motion frame sheet ------------------------------------------------------
def build_candidate_edit(project: Project, change: str, direction: str | None = None) -> list[Seg]:
    c = change.strip().rstrip(".")
    bg = _background(project, ", no text, no labels, no frame, no grid lines.", "，不要文字、标注、边框或网格线。")
    if direction:
        v, vz = DIR_NAMES.get(direction, direction), DIR_NAMES_ZH.get(direction, direction)
        return [
            _header(),
            Seg("task", "画什么", f"Image content: ONE pixel-art character, a single {v} view, redrawn with exactly ONE change.", f"把一个角色的{vz}单张重画一遍，只改一处。", CODE),
            Seg("reference", "参考图怎么用", f"- Reference: the FIRST attached image is the drawn view. Redraw it identically: same character, same strict {v} view, same pose, "
                "same size, same pixel grid, same palette. The SECOND attached image is the character's approved design sheet; it is the truth for any detail the change touches.",
                f"参考图：第一张是画好的{vz}，原样重画（同一人、同一朝向、姿势、大小、像素格、配色）。第二张是已采用的设计稿，改动涉及的细节以它为准。", CODE),
            Seg("change", "要改的那一处", f"- The ONE change: {c}. Every other detail stays exactly as in the first image.", f"只改：{c}。其余一律和第一张一样。", "你在「改一处」里写的话"),
            Seg("layout", "版式", "- Layout: the figure alone in the middle, about half of the image height, wide empty space around it, standing on a baseline.",
                "版式：人物单独站在画面中间，约占一半高，四周留空，站在基线上。", CODE),
            bg, _aspect_seg(project),
        ]
    return [
        _header(),
        Seg("task", "画什么", "Image content: the same animation frame sheet, redrawn with exactly ONE change.", "把同一张动作帧表重画一遍，只改一处。", CODE),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is the drawn sheet. Keep its grid exactly: the same number of frames in the same cells and order, "
            "each frame's pose, position and facing unchanged, the same size, pixel grid and palette.",
            "参考图：附上的是画好的帧表。格子完全不变：帧数、位置、顺序、每帧的姿势和朝向、大小、像素格、配色都不变。", CODE),
        Seg("change", "要改的那一处", f"- The ONE change: {c}. Every other detail of every frame stays exactly as in the reference.", f"只改：{c}。每一帧的其余细节都和参考图一样。", "你在「改一处」里写的话"),
        bg, _aspect_seg(project),
    ]


def compile_candidate_edit_prompt(project: Project, change: str, direction: str | None = None) -> str:
    """One change to one picture: a single view cut (`direction` given) or a motion frame sheet."""
    return text(build_candidate_edit(project, change, direction))


# --- motion frame sheets ---------------------------------------------------------------------------------------------------
REFERENCE_LINE = ("- Reference: the first attached image is this character's approved reference for the direction you draw (a single still). "
                  "Draw exactly this character (same colours, outfit, accessories, proportions) turned that way; do not copy its pose or layout.")
REFERENCE_ZH = "参考图：第一张是这个角色在这个朝向上已采用的单张。照它画这个角色（配色、衣服、配饰、比例都照它），但不要照抄它的姿势和版式。"
# Motion prompts carry no camera line and no size instruction (§74): "a classic 16-bit RPG" view and "draw it SMALL, half the cell"
# both made every draw short and stocky; the reference view already shows the game camera, and the size is set in conversion.
PROPORTION_LINE = ("- Proportions: keep the reference character's exact proportions: the same height-to-width ratio, the same head size relative to "
                   "the body, full-length legs. Do not shorten the legs, do not enlarge the head, do not make the figure stockier.")
PROPORTION_ZH = "比例：完全照参考图的比例——高宽比、头和身体的比例、腿长都一样。不要缩短腿、放大头或画得更矮胖。"
POSE_LINE = ("- Pose guide: the LAST attached image is a pose guide laid out like the output grid: a grey mannequin in the exact pose of every frame "
             "(same cell, same order). Draw the character in each cell with that cell's pose: the same leg positions (which foot is forward, which is "
             "lifted), the same arm swing and facing direction. Keep the guide's small amplitude; do not exaggerate. Take only the pose from the mannequin, never its "
             "size or build: the character keeps the reference image's proportions, with large, clearly visible pixel blocks (a low-resolution look), the same size in every cell. The mannequin is "
             "ONLY a pose reference: do not draw it, its grey colour, outline or proportions; replace it completely with the character.")
POSE_ZH = ("姿势引导：最后一张是和输出同样排版的灰色人偶，每格一个姿势。每格照它的姿势画（哪只脚在前、哪只抬起、手臂怎么摆、朝哪边），幅度保持小。"
           "只取姿势，不取人偶的大小和体型；比例照参考图，像素块大而清楚，每格一样大。不要把人偶本身画出来。")
# _limbs / _body guides colour the sides (§95). One short legend of how to read the picture replaces the grey-mannequin line and the
# per-frame wording (§96): a dense list of rules held the model back more than it helped.
POSE_KEY_LINE = ("- Pose guide: the LAST attached image is a simple mannequin in the pose of every frame, in the same grid and order. How to read "
                 "it: the grey ball is the head, and the small light dot on it is the nose, so it shows where the face points (no dot: seen from "
                 "behind). The grey block is the body. The BLUE arm and leg are the character's LEFT arm and leg; the ORANGE arm and leg are its "
                 "RIGHT ones. Limbs drawn on top are nearer the viewer. Give the character each cell's pose: which leg is forward and which arm "
                 "swings forward. Dark rings mark the joints (knee, elbow, ankle); the flat shadow and line under the feet are the ground, so you can see "
                 "which foot is planted and which is lifted. Everything else (proportions, clothes, style) comes from the reference; never draw the "
                 "mannequin, its colours or the ground marks.")
POSE_KEY_ZH = ("姿势引导：最后一张是每帧一个姿势的简笔人偶，排版和顺序同输出。读法：灰球是头，上面的小亮点是鼻子（没有亮点就是背面）；灰块是身体；"
               "蓝色手脚是角色的左手左脚，橙色是右手右脚；画在上层的离观众更近；深色圆圈是关节；脚下的影子和线是地面，看得出哪只脚着地。"
               "每格照它画出哪条腿在前、哪只手臂向前摆。其余（比例、衣服、画风）都照参考图；人偶、它的颜色和地面标记都不要画。")
POSE_LEGS_LINE = ("- Leg guide: the LAST attached image is a guide laid out like the output grid. It shows ONLY the two legs and feet (dark and light grey) "
                  "of every frame (same cell, same order). Draw the character's legs and feet exactly like that in each cell: same stride, same foot "
                  "positions, small amplitude. EVERYTHING ABOVE THE HIPS (the whole upper body, head and arms included) must be the very same drawing in "
                  "every cell, copied from the character reference, facing the same way, with the same width and the same shapes; the arms only swing "
                  "slightly with the steps and the body bobs up and down slightly. Draw the character with large, clearly "
                  "visible pixel blocks, the same size in every cell. The grey legs are ONLY a reference: do not draw them or their grey colour.")
POSE_LEGS_ZH = ("腿部引导：最后一张只画了每帧的两条腿（深灰、浅灰），排版同输出。每格的腿脚照它画：步幅、脚的位置一样，幅度小。"
                "髋部以上（上身、头、手臂）每格都是同一张画，照参考图，朝向、宽度、形状不变；手臂随步子轻摆，身体轻微上下起伏。像素块大而清楚，每格一样大。不要画灰色的腿。")
# A motion drawn one row at a time (§101): the guide image is just that row, so say which part of the cycle it is.
ROW_LINE = "- This image is only row {row} of {rows} of the {frames}-frame cycle (frames {a} to {b}): draw just these {cols} frames in one row."
ROW_ZH = "这张只画 {frames} 帧循环中的第 {row}/{rows} 行（第 {a}～{b} 帧）：一行只画这 {cols} 帧。"


def build_motion(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None, reference: bool = False,
                 pose_guide: bool = False, pose_steps: list[str] | None = None, pose_legs: bool = False, pose_sides: bool = False,
                 row: tuple[int, int] | None = None) -> list[Seg]:
    cols, rows = project.sheet_layout(clip["frames"])
    frames = clip["frames"]
    row_seg = Seg("row", "分行", "", "", "")
    if row:   # (row index, rows): this draw is one row of the sheet
        kw = dict(row=row[0] + 1, rows=rows, frames=frames, a=row[0] * cols + 1, b=(row[0] + 1) * cols, cols=cols)
        row_seg = Seg("row", "分行", ROW_LINE.format(**kw), ROW_ZH.format(**kw), "按行出图（§101）")
        frames, rows = cols, 1
    clip_en, clip_zh, clip_src = _clip(clip)
    style, style_src = _style(project)
    forbidden = never_add(character["bible"], "extra props, extra characters")
    guide_src = f"动作集 pose_guide = {clip.get('pose_guide')}"
    pose = Seg("pose", "姿势引导", "", "", "")
    if pose_guide:
        pose = (Seg("pose", "姿势引导（彩色人偶）", POSE_KEY_LINE, POSE_KEY_ZH, guide_src) if pose_sides else
                Seg("pose", "姿势引导（只有腿）", POSE_LEGS_LINE, POSE_LEGS_ZH, guide_src) if pose_legs else
                Seg("pose", "姿势引导（灰色人偶）", POSE_LINE, POSE_ZH, guide_src))
    steps = Seg("steps", "逐帧姿势", "", "", "")
    if pose_guide and pose_steps and not pose_sides:
        line = " ".join(f"Frame {i + 1}: {t}." for i, t in enumerate(pose_steps))
        steps = Seg("steps", "逐帧姿势", "- Pose of each frame (the character's own left and right): " + line, "每帧的姿势（角色自己的左右）：" + line, "姿势引导的逐帧说明")
    name, key, czh = _chroma(project)
    return [
        _header(),
        Seg("task", "画什么", "Image content: a pixel-art sprite sheet for a 2D game.", "画一张 2D 游戏用的像素风动作帧表。", CODE),
        Seg("character", "角色", f"- Character: {motion_character_text(character)}. Style: {style}.", f"角色：参考图里的那个角色（不描述长相）。画风：{style}",
            "代码（长相只来自参考图）+ " + style_src),
        Seg("forbidden", "不要画", f"- Never add: {forbidden}.", f"不要画：{forbidden}。",
            "角色档案：负向提示" if (character["bible"].get("sheet_negative") or "").strip() else "代码默认"),
        Seg("animation", "动作", f"- Animation: {clip_en}, {DIRECTIONS[direction]}, {frames} frames.",
            f"动作：{clip_zh}；{DIRECTIONS_ZH[direction]}；{frames} 帧。", clip_src),
        _avoid(avoid),
        Seg("reference", "参考图怎么用", REFERENCE_LINE if reference else "", REFERENCE_ZH if reference else "", CODE),
        Seg("proportion", "比例", PROPORTION_LINE if reference else "", PROPORTION_ZH if reference else "", CODE),
        pose, row_seg, steps,
        Seg("layout", "版式", f"- Layout: a strict grid of {cols} columns x {rows} rows, all cells the same size. Frame order left-to-right, top row first. "
            "One character per cell, centered, feet on the same baseline in every cell, same size in every cell. Clear empty gap between cells.",
            f"版式：严格的 {cols} 列 × {rows} 行网格，格子一样大；帧序从左到右、从上到下；每格一个角色，居中，脚在同一基线上，大小一致；格子之间留空。",
            "代码 + project.json generation.sheet_layout"),
        Seg("background", "背景", f"- Background: solid flat {name} {key} everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.",
            f"背景：整张纯{czh}色 {key}，不要渐变、地面阴影、文字、标注、网格线或边框。", "project.json generation.chroma_key"),
        _aspect_seg(project),
    ]


# --- a pose still (§156): the adopted view of one direction redrawn in another pose; the battle clips start from it -----------
def build_pose_still(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None) -> list[Seg]:
    clip_en, clip_zh, clip_src = _clip(clip)
    v, vz = DIR_NAMES.get(direction, direction), DIR_NAMES_ZH.get(direction, direction)
    forbidden = never_add(character["bible"], "extra props, extra characters")
    return [
        _header(),
        Seg("task", "画什么", f"Image content: ONE pixel-art character, a single {v} view, the same character as the attached image in a new pose.",
            f"画一个像素角色的{vz}单张：和参考图同一个人，换一个姿势。", CODE),
        Seg("pose", "姿势", f"- Pose: {clip_en}.", f"姿势：{clip_zh}。", clip_src),
        Seg("reference", "参考图怎么用", f"- Reference: the attached image is this character's approved {v} view. Same character, same strict {v} facing, "
            "same size, same pixel grid and block size, same palette and proportions; only the pose changes.",
            f"参考图：附上的是这个角色已采用的{vz}。同一个人、同一朝向、同样大小、像素格和块大小、配色和比例，只改姿势。", CODE),
        Seg("forbidden", "不要画", f"- Never add: {forbidden}.", f"不要画：{forbidden}。",
            "角色档案：负向提示" if (character["bible"].get("sheet_negative") or "").strip() else "代码默认"),
        _avoid(avoid),
        Seg("layout", "版式", "- Layout: the figure alone in the middle, about half of the image height, wide empty space around it, feet on a baseline.",
            "版式：人物单独在画面中间，约占一半高，四周留空，脚在基线上。", CODE),
        _background(project, ", no shadow, no text, no labels, no frame, no grid lines.", "，不要阴影、文字、标注、边框或网格线。"),
        _aspect_seg(project),
    ]


# --- one environment prop: no animation, a pixel-art still ------------------------------------------------------------------
ENV_DEFAULT_VIEW = "three-quarter top-down view like a classic 16-bit RPG: seen from slightly above, the front face and a little of the roof or crown visible."


def build_env(project: Project, character: dict, avoid: list[str] | None = None, reference: bool = False, block_px: int = 6,
              view: str | None = None) -> list[Seg]:
    bible = character["bible"]
    typed = (bible.get("sheet_prompt") or "").strip()
    # with a reference the look comes from the picture only (§136); the typed description is used only when there is no picture
    obj = "the prop in the reference image" if reference or not typed else typed
    obj_zh = "参考图里的那个道具（不描述长相）" if obj != typed else obj
    style, style_src = _style(project)
    forbidden = never_add(bible, "people, animals, text")
    v = view or project.art.get("env_view") or ENV_DEFAULT_VIEW
    v_src = "资产类别的 view（project.json classes）" if view else "project.json art.env_view" if project.art.get("env_view") else "代码默认视角"
    name, key, czh = _chroma(project)
    return [
        _header(),
        Seg("task", "画什么", "Image content: ONE single environment prop for a 2D game, drawn as true low-resolution pixel art.", "画一个 2D 游戏用的环境道具，真正的低分辨率像素画。", CODE),
        Seg("object", "物件", f"- Object: {obj}. Style: {style}.", f"物件：{obj_zh}。画风：{style}", ("角色档案：正向提示 + " if obj == typed else "代码模板 + ") + style_src),
        Seg("forbidden", "不要画", f"- Never add: {forbidden}.", f"不要画：{forbidden}。", "角色档案：负向提示" if (bible.get("sheet_negative") or "").strip() else "代码默认"),
        Seg("pixels", "像素画规则", "- Pixel art rules: the picture must look like it was drawn on a small pixel grid and enlarged with nearest-neighbour: every pixel is a "
            f"clearly visible square block of the same size (each block about {block_px} screen pixels), hard edges, NO anti-aliasing, NO smooth gradients, NO painterly "
            "brush texture, NO blur, NO dithering noise. Flat colour regions with one highlight tone and one shadow tone per material, a 1-block dark outline around "
            "the whole silhouette, a small limited palette (about 16 colours).",
            f"像素画规则：像是在小网格上画好再最近邻放大——每个像素是同样大小的清楚方块（每块约 {block_px} 个屏幕像素），硬边，不要抗锯齿、平滑渐变、"
            "笔刷质感、模糊或抖动噪点。每种材质平涂，一个亮色一个暗色，整个轮廓一圈 1 块宽的深色描边，配色少（约 16 色）。",
            "代码（唯一保留像素数字的模板）+ 资产类别 block_hint_px"),
        Seg("view", "视角", f"- View: {v} The object stands upright; its base is the lowest point.", f"视角：{v} 物件立着，底座是最低点。", v_src),
        _avoid(avoid),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is this prop's approved design sheet. Draw exactly this prop (same colours, shapes, proportions); "
            "do not copy the sheet's layout." if reference else "", "参考图：附上的是这个道具已采用的设计稿。照它画（配色、形状、比例），不要照抄设计稿的版式。" if reference else "", CODE),
        Seg("layout", "版式", "- Layout: exactly one object, centered, fully inside the image with a wide empty margin on every side, nothing else in the picture. "
            "No ground patch, no cast shadow, no grass around the base, no people.", "版式：只有一个物件，居中，完整在画面里，四周留宽边，不要地面、投影、底部的草或人。", CODE),
        Seg("background", "背景", f"- Background: solid flat {name} {key} everywhere, no gradient, no text, no labels, no grid lines, no borders.",
            f"背景：整张纯{czh}色 {key}，不要渐变、文字、标注、网格线或边框。", "project.json generation.chroma_key"),
        _aspect_seg(project),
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


# --- video (§116): Flow animates the approved view; the picture is the whole look ------------------------------------------
def build_video(project: Project, direction: str, clip: str = "walk", ref_video: str | None = None, clip_def: dict | None = None) -> list[Seg]:
    clip_en, clip_zh, clip_src = _clip(clip_def or {"clip": clip})
    name, key, czh = _chroma(project)
    # a battle clip starts from the adopted stance (§156): the first image already shows the pose, so no lead-in to reach it
    start = " The first image already shows the starting pose: begin moving from it right away." if (clip_def or {}).get("start") else ""
    start_zh = "第一张图已经是起始姿势：直接从它开始动。" if start else ""
    # a one-shot motion is cut evenly over the whole clip (videoframes.video_to_frames), so it must happen once and fill it (§159)
    once = clip_def is not None and not clip_def.get("loop", True)
    return [
        Seg("task", "画什么", f"Pixel-art animation of the character in the first image: {clip_en}, in place, {DIRECTIONS[direction]}.{start}",
            f"让第一张图里的角色动起来（像素风）：{clip_zh}；原地；{DIRECTIONS_ZH[direction]}。{start_zh}", clip_src),
        Seg("look", "长相", "Keep the character exactly as in the first image.", "角色完全照第一张图，不改任何样子（长相只来自参考图）。", CODE),
        Seg("pace", "节奏", "Steady, even pace through the whole clip.", "整段节奏均匀、稳定。", CODE),
        Seg("once", "只做一次", "Perform it exactly once, slowly enough to fill the whole clip; do not repeat it." if once else "",
            "整段只做一次，放慢到铺满整段，不要重复。" if once else "", CODE if once else ""),
        Seg("ref_video", "动作参考视频", "Follow the motion of the reference video." if ref_video else "", "动作跟随参考视频。" if ref_video else "", f"视频任务指定的参考视频：{ref_video}" if ref_video else ""),
        Seg("camera", "镜头", "Fixed camera, no zoom, no pan.", "镜头固定，不推拉、不平移。", CODE),
        Seg("background", "背景", f"Flat solid {name} ({key}) background, no ground, no shadow, no text.", f"背景纯{czh}色（{key}），没有地面、阴影、文字。", "project.json generation.chroma_key"),
        Seg("pixels", "像素感", "Keep the hard pixel-art look.", "保持硬边像素画的样子。", CODE),
    ]


def compile_video_prompt(project: Project, direction: str, clip: str = "walk", ref_video: str | None = None, clip_def: dict | None = None) -> str:
    return " ".join(s.en for s in build_video(project, direction, clip, ref_video, clip_def) if s.en)


def _gcd(a: int, b: int) -> int:
    return a if b == 0 else _gcd(b, a % b)


def load_character_file(path: Path) -> dict:
    import json

    return json.loads(path.read_text(encoding="utf-8"))
