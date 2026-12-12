"""Motion, pose, video and environment prompts."""
from __future__ import annotations

from .config import Project
from .prompt_common import (
    CODE,
    DIRECTIONS,
    DIRECTIONS_ZH,
    Seg,
    _aspect_seg,
    _avoid,
    _background,
    _chroma,
    _header,
    _key_guard,
    _style,
    motion_character_text,
    never_add,
)
from .prompt_sheet import (
    DIR_NAMES,
    DIR_NAMES_ZH,
    DRAWN_VIEW_ORDER,
)

# Tool-default clip wording (structure only, no numbers). Projects can override with a `prompt` field in the animation set.
CLIP_PROMPTS = {
    "idle": "idle loop: subtle breathing, feet stay planted; the last frame flows back into the first",
    "walk": "walk cycle: one even cycle, a full step with each foot, arms swinging alternately, small natural motion; loops seamlessly",
    "run": "run cycle: one even cycle with both legs, arms pumping alternately; loops seamlessly",
    "stance": "battle-ready stance: feet apart, knees slightly bent, weight forward, guard raised (anything the character carries held ready)",
    "battle_idle": "battle-ready stance loop: hold the stance, only subtle breathing and a slight weight shift, never relaxing out of it; loops seamlessly",
    "attack": "basic attack with what the character already holds (bare-handed: a punch), never adding a weapon: wind-up, strike, follow-through, back to the starting stance",
    "hurt": "a small, quick recoil as if startled by a push on the chest: the upper body leans back only a little with a slight head jerk, feet stay planted, arms stay close to the body, then settle back into the starting stance; the picture contains only the character, drawn exactly like the first image, with nothing else added",
    "dash": "quick evasive roll forward, tucking low and coming back up into the starting stance",
    "cast": "quick spell cast with an open hand, no chant: gather, thrust the hand forward to release, settle back into the starting stance; never adding a weapon or staff, and no glow, projectile or effect (spell effects are separate assets)",
    "charge": "holding a charged spell: hand held forward, body braced and steady, only a slight tremble and breath; no glow or effect; loops seamlessly",
    "interact": "a simple interaction, standing still: feet stay planted, no step, no walking, the body keeps its size and its distance from the camera; raise one hand to chest height as if pressing a button or touching something just in front of it, hold a moment, then lower the hand back to the starting pose",
    "move": "movement loop for a creature: even cycle that loops seamlessly",
}
CLIP_ZH = {
    "idle": "待机循环：轻微呼吸，双脚不动；最后一帧自然接回第一帧",
    "walk": "行走循环：一个均匀的周期，两只脚各迈一步，双臂交替摆动，动作小而自然；无缝循环",
    "run": "跑步循环：一个均匀的周期，双腿都跑到，双臂交替摆动；无缝循环",
    "stance": "战斗架势：两脚分开、膝盖微屈、重心前倾、举起防守（随身带的东西握在手里备战）",
    "battle_idle": "战斗待机循环：保持架势，只有轻微呼吸和重心移动，不放松回站姿；无缝循环",
    "attack": "普通攻击：用角色手里本来就有的东西（空手就出拳），不添武器；蓄力、出手、收势、回到起始架势",
    "hurt": "受击：像胸口被轻推了一下，很小很快的一缩：上身只往后仰一点、头微微一顿，双脚不动，手臂贴近身体，然后回到起始架势；画面里只有角色自己，画法和第一张图完全一样，不添任何别的东西",
    "dash": "闪避：向前快速翻滚，压低身体，再起身回到起始架势",
    "cast": "快速施法：张开的手，不吟唱；聚力、手向前一推释放、收回到起始架势；不添武器或法杖，不画光效、弹体或特效（魔法特效是单独的素材）",
    "charge": "蓄力维持：手向前举，身体稳住，只有轻微颤动和呼吸；不画光效；无缝循环",
    "interact": "互动：站在原地做一个简单动作：双脚不动、不迈步不走动，身体大小和离镜头的远近不变；一只手抬到胸口高度，像按按钮或碰一下面前的东西，停一下，再放下回到起始姿势",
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
# _render guides (§217): the frames of a real motion drawn as a grey shaded 3D figure. The model repaints each figure instead of reading a symbol.
POSE_RENDER_LINE = ("- Pose guide: the LAST attached image is a sheet of grey 3D figures laid out like the output grid, one frame per cell, in order. "
                    "Redraw each grey figure as the character of the reference image: keep its pose exactly (the same silhouette, every leg and arm in the "
                    "same place, the same facing), the same size and position inside its cell. Only change the look: paint the character's clothes, face and "
                    "details over the figure. Every cell must be the same drawing of the same character, only the pose differs. Anything the character holds in the reference (a sword, a staff) is drawn in the hands. "
                    "Never leave any grey of the figure.")
POSE_RENDER_ZH = ("姿势引导：最后一张是灰色立体人像的帧表，排版同输出，每格一帧、顺序一致。把每个灰色人像改画成参考图里的角色：姿势原样保留"
                  "（轮廓、每条腿每只手的位置、朝向都不变），大小和在格子里的位置也不变，只换外观——在人像上画出角色的衣服、脸和细节。"
                  "每格是同一个角色的同一幅画，只有姿势不同。角色在参考图里拿着的东西（剑、法杖）要画在手上。不要留下人像的灰色。")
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
    render = pose_guide and str(clip.get("pose_guide") or "").endswith("_render")
    if render:
        pose = Seg("pose", "姿势引导（立体渲染图）", POSE_RENDER_LINE, POSE_RENDER_ZH, guide_src)
    elif pose_guide:
        pose = (Seg("pose", "姿势引导（彩色人偶）", POSE_KEY_LINE, POSE_KEY_ZH, guide_src) if pose_sides else
                Seg("pose", "姿势引导（只有腿）", POSE_LEGS_LINE, POSE_LEGS_ZH, guide_src) if pose_legs else
                Seg("pose", "姿势引导（灰色人偶）", POSE_LINE, POSE_ZH, guide_src))
    steps = Seg("steps", "逐帧姿势", "", "", "")
    if pose_guide and pose_steps and not pose_sides and not render:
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


# --- one three-view pose sheet; the battle clips start from its directional cuts ----------------
def build_pose_still(project: Project, character: dict, clip: dict, direction: str, avoid: list[str] | None = None) -> list[Seg]:
    clip_en, clip_zh, clip_src = _clip(clip)
    views = ", ".join(DIR_NAMES[d] for d in DRAWN_VIEW_ORDER)
    views_zh = "、".join(DIR_NAMES_ZH[d] for d in DRAWN_VIEW_ORDER)
    forbidden = never_add(character["bible"], "extra props, extra characters")
    return [
        _header(),
        Seg("task", "画什么", f"Image content: ONE pixel-art character design sheet with exactly THREE views in one horizontal row, from left to right: {views}. "
            "Show the same combat stance from three directions, not three animation frames. Do not draw a right-facing view.",
            f"画同一角色的一张三面战斗姿势图，从左到右：{views_zh}。是同一个战斗姿势的三个方向，不是三个动作帧。不要画朝右的一面。", CODE),
        Seg("pose", "姿势", f"- Pose: {clip_en}.", f"姿势：{clip_zh}。", clip_src),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is this character's approved three-view design sheet. "
            "Copy the identity, clothing, palette, proportions, pixel grid and block size. Only change the pose and add only the weapon required by the pose. "
            "All three views must show the same stance and consistent anatomy, grip and weapon; match the design sheet's facing angles (straight-on front, OT2 three-quarter left-facing side, and straight-on back views).",
            "参考图是已采用的三面设计稿。保持人物、服装、配色、比例、像素格和颗粒大小；只改姿势，武器只添加姿势要求的。"
            "三面姿势、身体结构、握法和武器一致，沿用设计稿的正面、八方旅人 2 式四分之三左侧和背面角度。", CODE),
        Seg("forbidden", "不要画", f"- Never add: {forbidden}.", f"不要画：{forbidden}。",
            "角色档案：负向提示" if (character["bible"].get("sheet_negative") or "").strip() else "代码默认"),
        _avoid(avoid),
        Seg("layout", "版式", "- Layout: three equally wide columns in a single row, one complete figure centered in each column, "
            "same scale and feet on one baseline. Leave clear background gaps between figures and margin around every figure, including the weapon. "
            "No overlapping or cropped body parts or weapons.",
            "版式：一行三个等宽区域，每区一个完整人物居中；大小一致，脚底在同一基线。人物之间留出清楚的背景间隔，"
            "人物和武器四周留空，不重叠、不裁断。", CODE),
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

# --- video (§116): Flow animates the supplied design or view -------------------------------------------------------------
def build_video(project: Project, direction: str | list[str], clip: str = "walk", ref_video: str | None = None, clip_def: dict | None = None) -> list[Seg]:
    clip_en, clip_zh, clip_src = _clip(clip_def or {"clip": clip})
    name, key, czh = _chroma(project)
    # a battle clip starts from the adopted stance (§156): the first image already shows the pose, so no lead-in to reach it
    start = " The first image already shows the starting pose: begin moving from it right away." if (clip_def or {}).get("start") else ""
    start_zh = "第一张图已经是起始姿势：直接从它开始动。" if start else ""
    # a one-shot motion is cut evenly over the whole clip (videoframes.video_to_frames), so it must happen once and fill it (§159)
    once = clip_def is not None and not clip_def.get("loop", True)
    if isinstance(direction, list):
        en = "; ".join(DIRECTIONS[d] for d in direction)
        zh = "、".join(DIRECTIONS_ZH[d] for d in direction)
        combat = (clip_def or {}).get("start", "view") != "view"
        reference = "adopted three-view combat stance sheet" if combat else "design sheet"
        reference_zh = "已采用的三面战斗姿势图" if combat else "设计稿"
        if name == "magenta":
            czh = "洋红"
        return [
            Seg("task", "画什么",
                f"Animate the same pixel-art character from the {reference}: {clip_en}. Three views in one horizontal row throughout the clip, left to right: {en}.{start}",
                f"请按{reference_zh}生成同一个角色的像素动画：{clip_zh}。全程横向排列三个朝向，从左到右依次是{zh}。{start_zh}", clip_src),
            Seg("layout", "版式",
                "Space the figures evenly and make them as large as possible without touching, overlapping, or leaving their own thirds of the canvas. "
                "Keep each figure in place, fully visible, and facing its assigned direction. Keep the camera fixed.",
                "三个角色水平、均匀地排在同一画布上。各自在自己的三分之一区域原地做动作，彼此留出空隙。在互不遮挡、不出框的前提下尽量放大。"
                f"全程沿用{reference_zh}从左到右的顺序，保持各自朝向、位置和大小。镜头固定。", CODE),
            Seg("look", "像素画风",
                f"Preserve the character's design, colours, pixel-art style, and pixel density from the {reference}.",
                f"角色的样貌、配色、像素画风和像素密度保持和{reference_zh}一致。", CODE),
            Seg("pace", "节奏",
                "Perform the motion once over the full clip." if once else "Keep the motion smooth, with a seamless loop.",
                "动作只做一次，铺满整段视频。" if once else "动作流畅，首尾无缝循环。", CODE),
            Seg("ref_video", "动作参考视频", "Follow the motion of the reference video." if ref_video else "",
                "动作跟随参考视频。" if ref_video else "", CODE if ref_video else ""),
            Seg("background", "背景", f"Use a single solid {name} ({key}) background across the entire canvas, with no text, ground or shadows.",
                f"整张画布背景固定为纯{czh}色（{key}），没有文字、地面或投影。", CODE),
        ]
    return [
        Seg("task", "画什么", f"Pixel-art animation of the character in the first image: {clip_en}, in place, {DIRECTIONS[direction]}.{start}",
            f"让第一张图里的角色动起来（像素风）：{clip_zh}；原地；{DIRECTIONS_ZH[direction]}。{start_zh}", clip_src),
        Seg("look", "长相", "Keep the character exactly as in the first image.", "角色完全照第一张图，不改任何样子（长相只来自参考图）。", CODE),
        Seg("secondary", "飘动的部分", "If, and only if, the character in the first image already has loose parts (such as a cape, scarf, ribbon, tassels or a long hem), "
            "they only follow the body: they move no more than the body's own motion pushes them, the same in every direction. In a calm motion "
            "(breathing, standing in place) they hang almost still; they never flap, billow or fly up on their own. Never add any part the first image does not show.",
            "只有当第一张图里的角色本来就带着松垂的部分（比如披风、围巾、飘带、流苏、长下摆）时，它们才跟着身体动：身体推它多少就动多少，各个朝向一致。"
            "动作很轻（呼吸、原地站着）时它们几乎垂着不动，绝不自己甩动、鼓起、飞起来；图里没有的东西一律不要加。", CODE),
        Seg("pace", "节奏", "Steady, even pace through the whole clip.", "整段节奏均匀、稳定。", CODE),
        Seg("once", "只做一次", "Perform it exactly once, slowly enough to fill the whole clip; do not repeat it." if once else "",
            "整段只做一次，放慢到铺满整段，不要重复。" if once else "", CODE if once else ""),
        Seg("ref_video", "动作参考视频", "Follow the motion of the reference video." if ref_video else "", "动作跟随参考视频。" if ref_video else "", f"视频任务指定的参考视频：{ref_video}" if ref_video else ""),
        Seg("camera", "镜头", "Fixed camera, no zoom, no pan.", "镜头固定，不推拉、不平移。", CODE),
        Seg("background", "背景", f"Flat solid {name} ({key}) background, no ground, no shadow, no text. {_key_guard(name, key, czh)[0]}",
            f"背景纯{czh}色（{key}），没有地面、阴影、文字。{_key_guard(name, key, czh)[1]}", "project.json generation.chroma_key + 抠色死规定（CODE）"),
        Seg("pixels", "像素感", "Keep the hard pixel-art look.", "保持硬边像素画的样子。", CODE),
    ]


def compile_video_prompt(project: Project, direction: str | list[str], clip: str = "walk", ref_video: str | None = None, clip_def: dict | None = None) -> str:
    segments = build_video(project, direction, clip, ref_video, clip_def)
    if isinstance(direction, list):
        return "".join(s.zh for s in segments if s.zh)
    return " ".join(s.en for s in segments if s.en)
