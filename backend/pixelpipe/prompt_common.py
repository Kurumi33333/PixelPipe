"""Prompt segments, shared visual rules and bilingual output."""
from __future__ import annotations

import re
from typing import NamedTuple

from .config import Project


class Seg(NamedTuple):
    key: str      # stable id of the part
    title: str    # what this part is for (Chinese)
    en: str       # the text sent (one or more lines)
    zh: str       # a Chinese reading of it
    source: str   # where its wording comes from (Chinese)


_ZH: dict[str, str] = {}   # compiled English prompt -> its Chinese reading, so the origin dialog can show both (codex.draw saves it next to the run)


def text(segs: list[Seg]) -> str:
    """The prompt as sent: the agent header, a blank line, then the parts one per line (the image tool gets what follows the header)."""
    head, body = segs[0], [s for s in segs[1:] if s.en]
    if head.key == "header":
        en = head.en + "\n\n" + "\n".join(s.en for s in body) + "\n"
        zh = (head.zh or head.en) + "\n\n" + "\n".join(s.zh or s.en for s in body) + "\n"
    else:
        en = "\n".join(s.en for s in segs if s.en) + "\n"
        zh = "\n".join(s.zh or s.en for s in segs if s.en) + "\n"
    if len(_ZH) > 64:
        _ZH.pop(next(iter(_ZH)))
    _ZH[en] = zh
    return en


def zh_of(prompt: str) -> str | None:
    """The Chinese reading of a prompt compiled by `text` (None when it was not compiled here)."""
    return _ZH.get(prompt)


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

DIRECTIONS = {
    "s": "facing the viewer (front / south view)",
    "n": "facing away from the viewer (back / north view)",
    "e": "facing right (side view, east)",
    "w": "facing left (side view, west)",
}
DIRECTIONS_ZH = {"s": "面朝观众（正面 / 南）", "n": "背对观众（背面 / 北）", "e": "面朝右（侧面 / 东）", "w": "面朝左（侧面 / 西）"}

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


def _pixel_grid(creature: bool = False) -> Seg:
    """§339: the craft that matched the hand-pixeled target lineup (§338). Proportions are written by hand (a model's own estimate
    of them is wrong); the old "32x48 canvas, fewer bigger blocks" wording produced rough, stilted figures and is gone."""
    body = (
        "Keep the creature's species-specific anatomy, limb count and proportions. Use a clear silhouette and readable markings. "
        if creature else
        "Match the compact, grounded Octopath Traveler 2 / CotC sprite proportions of the target anchor: "
        "2.5-2.7 heads tall (head with sculpted hair taking ~38-42% of total height), sturdy layered shoulders and torso (overall width-to-height ~0.54-0.60), "
        "short arms ending at hip level, and short crisp legs (~24-28% of total height; ~32-38 pixel blocks tall per character). "
        "Keep the sprite mature and heroic through restrained 1x2 pixel dark eyes, crisp hair contours and realistic grounded 16-bit shading — "
        "NEVER stretched, tall, lanky, skinny or long-legged, and NEVER cute balloon-headed candy-colored baby chibi. "
    )
    body_zh = (
        "保持该生物的解剖结构、肢体数量和比例，剪影清楚，纹样易辨认。"
        if creature else
        "对齐目标锚点图里八方旅人 2 / CotC 的经典紧凑像素比例：约 2.5–2.7 头身（含发型头部占总高约 38%–42%）、扎实有层次的肩部与躯干（整体宽/高约 0.54–0.60）、短手臂自然收至腰胯、双腿短促利落（仅占总高约 24%–28%，每角色约 32–38 像素格高）。通过克制的 1×2 深色小眼、干练发型块面和写实冷暖明暗保持成熟帅气——绝不拉成瘦高长腿竹竿，也不画糖果色萌系大眼幼态。"
    )
    details = ""
    details_zh = ""
    anchor = "craft and shading only, keeping the creature's own anatomy." if creature else "craft, shading, proportions, facing angles and tight closed-leg standing stance, but copy none of its characters, faces or costumes."
    anchor_zh = "只学工艺和明暗，保持生物自己的解剖结构。" if creature else "学它的工艺、明暗、比例、朝向角度和零缝隙并腿站姿，但不抄它的人物、脸或服装。"
    return Seg(
        "pixel_grid", "像素工艺",
        f"- Pixel craft: hand-pixeled 16-bit JRPG sprite style (Octopath-like). {body}"
        "Every pixel is a clearly visible square block of identical size on one regular grid, hard nearest-neighbor edges, "
        f"no anti-aliasing, no gradients, no blur. {details}Shade every material in 3-4 hue-shifted tones: light from the upper left, "
        "warm highlights, cool purple-blue shadows. Rich 16-bit palette (about 20-32 colours), saturated and vivid with crisp accent colours for trim, belts and clasps. Selective 1-block dark outline tinted to the local "
        f"colour (not pure black). Every pixel purposeful: no noise, no dithering. If a target-quality image is attached, match its {anchor}",
        f"像素工艺：手点 16 位 JRPG 精灵风（八方旅人那类）。{body_zh}每个像素是同样大小的清晰方块，排在一张规则网格上，硬边，不要抗锯齿、渐变、模糊。"
        f"{details_zh}每种材质 3–4 阶偏色明暗：光从左上来，"
        "暖高光、冷紫蓝阴影。丰富 16 位色板（约 20–32 色），饱和鲜明，带清晰的滚边、腰带与金属扣点缀色。选择性 1 块深色描边，描边带所在部位的色相（不是纯黑）。每个像素都有用途：不要噪点、抖动。"
        f"如果附了目标质量图，{anchor_zh}", CODE)


def _idle(creature: bool = False) -> Seg:
    """Describe the neutral pose for a new design sheet."""
    if creature:
        return Seg(
            "idle", "待机姿态",
            "- Idle pose: a calm, natural resting pose that can loop with only subtle breathing: grounded creatures stand on their own feet or paws, "
            "hovering ones hold one level height. Nothing is carried, ridden or held, and no saddle, gear or props are added. "
            "Draw the creature at its own natural scale, filling its share of the picture like the other views; do not shrink or enlarge it to a human size.",
            "待机姿态：平静自然的休息姿态，只靠轻微呼吸就能循环：地面生物站在自己的脚或爪上，悬浮生物保持同一高度。不携带、不骑乘、不拿任何东西，"
            "不加鞍具、装备或道具。按生物自己的尺度画，各朝向一样大，不要缩放成人形大小。", CODE)
    return Seg(
        "idle", "待机姿态",
        "- Pose: match the exact tight, closed-leg standing pose of the three-view target anchor in ALL THREE views (even for male characters in trousers). "
        "CRITICAL LEG RULE PER VIEW: "
        "1) Front (south) AND Back (north): both trousers, calves, ankles and boots pressed completely flush together on the centerline with ZERO magenta background gap anywhere between the legs or boots (only a single 1-pixel dark vertical center seam). "
        "CRITICAL STRAIGHT-FEET RULE: both boots must point STRAIGHT FORWARD parallel to each other (| |), shaped as narrow vertical rectangles whose outer edges drop straight down from the shins/ankles — NEVER flaring wider at the toes, NEVER duck-footed, NEVER outward-pointing toes, NEVER V-shaped feet, NEVER parted in either front or back view. "
        "2) Side (west 3/4 left): both legs and boots tucked tightly together directly under the body with ZERO magenta gap between the legs (standing still, NOT mid-stride and NOT stepping apart). "
        "Both short arms rest naturally close to the waist and hips, hands relaxed at hip level (never long dangling arms down to the thighs); no raised arms or gestures. "
        "Keep garment lengths (especially cloaks, capes and belts) consistent across front, west and back views.",
        "姿势：三个朝向都严格对齐目标锚点图的紧凑并腿站姿（穿裤装的男性角色也不例外）。"
        "分朝向腿部硬规定："
        "1）正面（南）与背面（北）：双腿裤管、小腿、脚踝与两靴紧贴中线并拢，双腿与两靴之间绝不能露出任何洋红背景缝隙（中间只隔 1 像素深色中缝线）；"
        "脚部直向硬规定：双靴必须笔直朝正前方平行摆放（| |），靴子外沿从脚踝笔直垂直落下，鞋尖绝不向左右外撇变宽——严禁外八字、八字脚、鞋尖外张或双腿分开；"
        "2）侧面（OT2 四分之三朝左）：双腿与两靴在身体正下方紧密收拢靠在一起，腿间不露洋红缝隙（原地静立，不要迈步张开）。"
        "两条短手臂自然贴近腰胯下垂放松，手掌停在胯部高度（不要画成垂到大腿的长手臂），不抬手不做手势；披风/斗篷与腰带的长度和位置在正、侧、背三面保持一致。", CODE)


def _camera(project: Project, inline: bool = False) -> Seg:
    v = project.art.get("view")
    if not v:
        return Seg("camera", "镜头", "", "", "")
    return Seg("camera", "镜头", (" Camera: " if inline else "- Camera: ") + v, f"镜头：{v}", "project.json art.view")


def _style(project: Project) -> tuple[str, str]:
    return project.style_text, "project.json art.style_tags"


def _background(project: Project, extra_en: str = "", extra_zh: str = "") -> Seg:
    name, key, zh = _chroma(project)
    guard_en, guard_zh = _key_guard(name, key, zh)
    return Seg("background", "背景", f"- Background: solid flat {name} {key} everywhere{extra_en} {guard_en}",
               f"背景：整张纯{zh}色 {key}{extra_zh}{guard_zh}", "project.json generation.chroma_key + 抠色死规定（CODE）")

# Hard rule (§354): the background colour is cut out afterwards, so any pixel of the character in that colour becomes a hole.
_KEY_NEAR = {
    "magenta": ("magenta, hot pink, fuchsia, bright purple or violet", "品红、玫红、亮紫或紫罗兰"),
    "green": ("green, lime or mint", "绿、青柠或薄荷色"),
    "blue": ("blue or cyan", "蓝或青色"),
}


def _key_guard(name: str, key: str, zh: str) -> tuple[str, str]:
    en_near, zh_near = _KEY_NEAR.get(name, (name, zh))
    purple_en = " Any purple, pink or violet clothing must be drawn as a dark, desaturated, blue-leaning aubergine." if name == "magenta" else ""
    purple_zh = " 紫色、粉色、紫罗兰色的衣物一律画成偏蓝的暗沉茄紫色。" if name == "magenta" else ""
    return (f"HARD RULE: the background colour {key} is removed later, so the character must NEVER contain it or any colour close to it "
            f"({en_near}) anywhere: not in skin, eyes, clothes, props, highlights, shadows or soft edges.{purple_en}",
            f"死规定：背景色 {key} 之后会被整体抠掉，所以角色身上任何地方（皮肤、眼睛、衣服、道具、高光、阴影、边缘）绝不能出现这个颜色或接近的颜色（{zh_near}）。"
            f"{purple_zh}")


def motion_character_text(character: dict) -> str:
    """Animation prompts name no design: the attached view is the only source of the look. The design-sheet prompt is not repeated:
    it would duplicate the picture, and after a sheet edit (a new hair colour, say) the old words would fight the new image."""
    return "the character in the reference image"

def _gcd(a: int, b: int) -> int:
    return a if b == 0 else _gcd(b, a % b)
