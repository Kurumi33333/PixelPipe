"""Design sheets, four views, and edits to generated art."""
from __future__ import annotations

from . import style_anchor
from .config import Project, mirror_source
from .prompt_common import (
    CODE,
    Seg,
    _aspect_seg,
    _background,
    _camera,
    _header,
    _idle,
    _negative,
    _pixel_grid,
    _style,
    text,
)
from .prompt_looks import (
    CREATURE_LIFE_STAGES,
    _variation_zh,
    is_creature,
    sheet_character_text,
)


def _creature_stage_rule(character: dict) -> list[Seg]:
    stage = character.get("variant_name")
    if not is_creature(character) or stage not in CREATURE_LIFE_STAGES:
        return []
    en, zh = CREATURE_LIFE_STAGES[stage]
    return [Seg(
        "life_stage", "成长阶段",
        f"- HARD RULE — life stage ({stage}): {en} All views must show the same individual at this stage. "
        "This rule takes priority over any conflicting age cues in the brief, appearance settings or reference images.",
        f"成长阶段固定为{stage}。{zh}设定、外观参数或参考图里的年龄特征有冲突时，以当前阶段为准。",
        CODE,
    )]


def _target(creature: bool = False) -> list[Seg]:
    """§339: the target-quality lineup is always the LAST attached image of a design-sheet draw."""
    if not style_anchor.path():
        return []
    if creature:
        return [Seg("target", "目标质量图",
            "- Target quality: use the LAST attached image for pixel craft and shading only. The creature's anatomy, proportions and markings come from its own setting.",
            "目标质量图：附的最后一张图只用于参考像素工艺和明暗，生物的结构、比例和纹样以它自己的设定为准。", "style_anchor/target_lineup.png")]
    return [Seg("target", "目标质量图",
        "- Target quality & stance anchor: the LAST attached image is a three-view hand-pixeled sprite anchor (front, OT2 three-quarter left, back) showing the exact craft, proportions, facing angles, three-view layout and tight closed-leg standing stance required. Match its pixel craft, compact Octopath Traveler 2 sprite proportions (~2.5-2.7 heads tall, grounded silhouette, short arms and short legs), facing angles, closed-leg stance (legs and boots touching with zero background gap) and straight parallel forward-pointing boots (never outward-splayed toes), with no accessories, while designing a completely original character with its own face, hair, colours and layered costume from the description above (do NOT copy its character, face or outfit).",
        "目标质量与站姿锚点图：附的最后一张图是三面手点像素参考（正面、OT2 四分之三朝左、背面），展示了要达到的像素工艺、八方旅人 2 式紧凑比例（约 2.5–2.7 头身、扎实剪影、短臂短腿）、三面视角、零缝隙并腿站姿和双脚笔直朝前平行（绝不外八）、无多余配饰。对齐它的画法、八方旅人 2 式紧凑比例（约 2.5–2.7 头身、扎实剪影、短臂短腿）、朝向角度、并腿与直脚站姿，同时严格按上方文字设定原创角色自己的脸、发型、配色和分层服饰（不抄图里的角色、脸或服装）。", "style_anchor/target_lineup.png")]


def build_sheet(project: Project, character: dict, source: str = "", variation: str = "", reference_labels: list[str] | None = None) -> list[Seg]:
    creature = is_creature(character)
    who = sheet_character_text(character, source)
    typed = bool((character["bible"].get("sheet_prompt") or "").strip())
    cam = _camera(project, inline=True)
    var_en = f" This draw MUST clearly look like: {variation}." if variation else ""
    references = []
    if reference_labels:
        listed = "、".join(reference_labels)
        references = [Seg(
            "references", "参考图怎么用",
            (f"- Reference images for the same creature, in order: {listed}. Preserve its recognizable anatomy, limb count, markings, colours and pixel-art craft. Adapt body size, proportions and silhouette to the requested life stage. Draw a new three-view design sheet in its natural neutral pose."
             if creature else f"- Reference images for the same character, in order: {listed}. Use them to preserve recognizable identity, signature hair, colours, clothing motifs and pixel-art rendering. Adapt the age, silhouette and outfit to the requested character version. Do not copy the source age, body proportions, pose or image layout; draw a new three-view design sheet."),
            (f"参考图按顺序是：{listed}。保留同一生物的结构、肢体数量、标志纹样、配色和像素工艺。按当前成长形态调整大小、比例和剪影，用自然姿态画一张新的三面设计稿。"
             if creature else f"参考图按顺序是：{listed}。它们用于保持同一角色的辨识特征、发型、配色、服装特点和像素画风。按当前变体要求调整年龄、身形和服装；不要照搬原图的年龄、身材比例、姿势或版式，重新画一张三面设计稿。"),
            "当前角色变体保存的参考图")]
    subject, subject_zh = ("creature", "生物") if creature else ("character", "角色")
    pose = (
        "in the same natural neutral pose suited to its anatomy. Align grounded forms by their natural points of support and hovering forms at a consistent height. Preserve the distinctive markings described in the setting. "
        if creature else "and standing on one shared baseline, all in the same pose, "
    )
    pose_zh = (
        "保持适合该生物结构的自然姿态。地面生物按自然支撑点对齐，悬浮生物保持同一悬浮高度。保留设定里的标志纹样。"
        if creature else "站在同一条基线上、都用下面给的待机姿势，"
    )
    costume = [] if creature else [Seg(
        "costume", "服饰层次",
        "- Costume design: match the Octopath Traveler 2 JRPG garment layering and silhouette readability of the target anchor — "
        "use 2-3 clean garment layers (such as a cloak, capelet, vest or tailored coat over a collared tunic), crisp collar/cuff/hem trim, "
        "a simple plain belt, dark trousers/skirt and structured boots. Avoid plain, featureless single-layer shirts and trousers. "
        "HARD NO-ACCESSORIES RULE: keep the character silhouette completely clean with NO accessories or hanging gear — NO weapons, daggers or swords, "
        "NO waist pouches, satchels, bags or backpacks, NO jewelry, earrings, necklaces, brooches, scarves or glasses, and NO held or hip-mounted props. "
        "Keep both hands completely empty.",
        "服饰层次：达到目标锚点图里八方旅人 2 级别的服装叠穿与剪影辨识度——采用 2–3 层利落叠穿（斗篷、短披肩、马甲或剪裁外套搭立领上衣），"
        "带清晰的领口/袖口/下摆滚边、简洁素面腰带与有层次的短靴，避免单层素色平涂衬衫长裤。"
        "无配饰硬规定：整体保持干净利落，绝不添加任何配饰或挂件——不画武器/短剑/长剑、不画腰包/挎包/背包、不画耳环/项链/胸针/眼镜/首饰/围巾等杂项挂饰，双手完全空着。",
        CODE,
    )]
    return [
        _header(),
        Seg("task", "画什么", f"Image content: a pixel-art {subject} design sheet for a 2D game.", f"画一张 2D 游戏用的像素风{subject_zh}设计稿。", CODE),
        *_creature_stage_rule(character),
        Seg("character", f"{subject_zh}（长相只在这里描述）", f"- {subject.capitalize()}, as the world describes it: {who}{var_en}" + ("" if creature else " Draw the face as sparsely as the target lineup does: small simple eyes, no mouth or only a tiny dash, a calm neutral expression, no broad smile or exaggerated emotion."),
            f"{subject_zh}（世界观里的描述）：{who}" + (f" 这一张必须明显是：{_variation_zh(variation)}。" if variation else ""),
            ("角色档案：正向提示（用户填写）" if typed else "资产清单里这个角色的原文") + ("；外观参数（锁定的 + 每次抽卡随机的）" if variation else "")),
        *costume,
        *references,
        *_target(creature),
        Seg("style", "画风",
            "- Style: use the attached reference images as the source of truth for the pixel-art rendering. Match their pixel scale, palette, outlines, shading and detail density; do not impose a different style.",
            "画风：以附加参考图为准，匹配它们的像素尺寸、配色、描边、明暗和细节密度，不要另套其他画风。",
            "附加参考图（角色参考图与目标质量图）"),
        _negative(character),
        _idle(creature),
        _pixel_grid(creature),
        Seg("layout", "版式", f"- Layout: the SAME {subject} exactly three times in one row, evenly spaced, each drawn the same size {pose}"
            "From left to right: 1) south, straight-on front view facing the viewer; 2) west, classic Octopath Traveler 2 three-quarter side view facing the LEFT edge "
            "(head and torso turned mostly left with the far eye and far shoulder subtly visible, matching OT2 side-walk sprites — NOT a flat 90-degree silhouette profile); "
            "3) north, straight-on back view facing away. "
            "Keep the three silhouettes separated by empty background; omit the east-facing view. "
            "Keep front and back straight-on, and keep the west view at this consistent OT2 three-quarter left-facing angle. Draw them as the game's "
            "camera sees them." + cam.en,
            f"版式：同一个{subject_zh}横向均匀排列，大小一样，{pose_zh}从左到右只画三面：正面朝南（正视）、左侧朝西（八方旅人 2 式四分之三左侧视角，头身朝左微侧可见远侧眼与肩，不要纯 90 度扁平全侧）、背面朝北（正背）。各面之间留空。"
            "按游戏镜头的视角画。" + (cam.zh if cam.en else ""), CODE + (" + project.json art.view" if cam.en else "")),
        _background(project, ", no text, no labels, no colour swatches or palette strip, no frame, no grid lines.",
                    "，不要文字、标注、色板条、边框或网格线。"),
        _aspect_seg(project),
    ]


def compile_sheet_prompt(project: Project, character: dict, source: str = "", variation: str = "", reference_labels: list[str] | None = None) -> str:
    return text(build_sheet(project, character, source, variation, reference_labels))


# One change to an approved design sheet, drawn in a fresh session with the sheet as the only reference (handbook §59.37): the
# rest of the figure is asked to stay as it is, so a hair colour or a carried item can change without a new character.
def build_sheet_edit(project: Project, change: str, character: dict | None = None) -> list[Seg]:
    c = change.strip().rstrip(".")
    return [
        _header(),
        Seg("task", "画什么", "Image content: the same pixel-art character design sheet, redrawn with exactly ONE change.", "把同一张设计稿重画一遍，只改一处。", CODE),
        *(_creature_stage_rule(character) if character else []),
        Seg("reference", "参考图怎么用", "- Reference: the attached image is the design sheet. Draw exactly three views in one row, in this order "
            "(south/front, west/OT2 three-quarter side facing the LEFT edge, north/back). Omit the east-facing view. Preserve the facing angles, size, pixel grid, pixel density, "
            "palette, clothes, props and proportions. Put all three on one shared baseline.",
            "参考图：原样画同一个角色，从左到右只保留南（正面）、西（八方旅人 2 式四分之三朝左）、北（背面）。朝向角度、大小、像素格、配色、衣服道具和比例保持一致。", CODE),
        Seg("change", "要改的那一处", f"- The ONE change: {c}. Every other detail stays exactly as in the reference.", f"只改：{c}。其余一律和参考图一样。", "你在「改一处」里写的话"),
        _background(project, ", no text, no labels, no colour swatches, no frame, no grid lines.", "，不要文字、标注、色板、边框或网格线。"),
        _aspect_seg(project),
    ]


def compile_sheet_edit_prompt(project: Project, change: str, character: dict | None = None) -> str:
    return text(build_sheet_edit(project, change, character))


# --- the four views (§59.18, §59.20): redrawn from the design sheet in one row, then cut apart. No character text. -------------
DIR_NAMES = {"s": "front", "n": "back", "e": "side (facing the RIGHT edge)", "w": "side (facing the LEFT edge)"}
DIR_NAMES_ZH = {"s": "正面", "n": "背面", "e": "侧面（朝右）", "w": "侧面（朝左）"}
VIEW_ORDER = ["s", "w", "e", "n"]   # historical four-view rows and reference indices
DRAWN_VIEW_ORDER = [direction for direction in VIEW_ORDER if not mirror_source(direction)]


def build_views(project: Project, character: dict) -> list[Seg]:
    style, style_src = _style(project)
    creature = is_creature(character)
    subject, subject_zh = ("creature", "生物") if creature else ("character", "角色")
    identity = "anatomy, limb count, markings, colours, proportions, life stage" if creature else "face, hair, outfit, carried items, colours, proportions"
    identity_zh = "结构、肢体数量、纹样、配色、比例、成长阶段" if creature else "脸、头发、衣服、随身物、配色、比例"
    pose = (
        "copy the exact resting pose and limb placement from the approved design sheet in every view. Align grounded forms by their natural points of support "
        "and hovering forms at a consistent height. Keep the scale consistent across views."
        if creature else "copy the exact pose from each matching view of the approved design sheet, including shoulder, elbow, wrist, hand and foot placement. "
        "If an arm hangs at the side in the reference, keep it there. Do not add a hand on the hip, a raised arm, or any other gesture absent from the reference. "
        "Both feet on one shared baseline; all views exactly the same height."
    )
    pose_zh = (
        "每个朝向严格照已采用设计稿的对应姿势和肢体位置。地面生物按自然支撑点对齐，悬浮生物保持同一悬浮高度。三个朝向的比例尺一致。"
        if creature else "逐面照搬已采用设计稿的姿势，保持肩、肘、手腕、手和脚的位置。参考里手臂垂在体侧，就保持下垂。"
        "不要加入参考里没有的叉腰、抬臂或其他手势。双脚在同一条基线上，三个一样高。"
    )
    return [
        _header(),
        Seg("task", "画什么", f"Image content: three views of ONE pixel-art {subject} for a 2D game, redrawn clean from a reference.",
            f"按参考图把一个像素{subject_zh}的三个朝向干净地重画一遍。", CODE),
        Seg("reference", "参考图怎么用", f"- Reference: the attached image is this {subject}'s approved design sheet. Draw exactly the same {subject} "
            f"({identity}) exactly three times in one row, in this order, left to right: 1) front view, straight-on facing the viewer "
            "2) side view, Octopath Traveler 2 three-quarter left-facing angle matching the design sheet's west view 3) back view, straight-on facing away. "
            "Preserve the exact facing angles of the design sheet.",
            f"参考图：附上的是已采用的设计稿。原样画这个{subject_zh}（{identity_zh}都照参考图），一排只画三个：正面、八方旅人 2 式四分之三左侧、背面，保持设计稿对应的朝向角度。", CODE),
        Seg("pose", "姿势", f"- Pose: {pose}", f"姿势：{pose_zh}", CODE),
        Seg("style", "画风", f"- Style: {style}.", f"画风：{style}", style_src),
        _negative(character),
        _camera(project),
        _pixel_grid(creature),
        Seg("layout", "版式", "- Layout: the three figures evenly spaced with wide empty space between and around them, each about half of the image height, nothing "
            "else in the picture. Clearly visible pixel blocks, the same pixel size in all three.",
            "版式：三个朝向均匀排开，四周留足空白，每个约占画面一半高，画面里没有别的东西。像素块清楚可见，三个的像素大小一致。", CODE),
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
            Seg("reference", "参考图怎么用", f"- Reference: the FIRST attached image is the drawn view. Redraw it identically: same character, same {v} view angle, same pose, "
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
