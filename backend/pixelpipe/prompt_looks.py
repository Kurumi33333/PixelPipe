"""Appearance options and rules for rolling character variants."""
from __future__ import annotations

import random
import re

# --- design sheet: the prompt describes a new character's look; family variants may also carry identity reference images -------
CREATURE_LIFE_STAGES = {
    "幼年体": (
        "Draw only the juvenile form of the same species. Make it visibly young through species-appropriate proportions: a compact body, "
        "softer contours and less developed features. A scaled-down adult still looks adult; change the proportions and silhouette. "
        "Exclude mature anatomy and traits reserved for the evolved form.",
        "四个朝向都画同一只幼年体。用适合物种的幼年比例表现年龄：身体紧凑、轮廓柔和、特征尚未发育完全。"
        "不要只缩小成年体。排除成熟体态和进化体专属特征。",
    ),
    "成年体": (
        "Draw only the fully grown form of the same species. Show mature proportions and developed features in the silhouette. "
        "Use the juvenile reference for species identity; its juvenile proportions must not carry over. Exclude traits reserved for evolution.",
        "四个朝向都画同一只成年体，轮廓要体现成熟的比例和发育完全的特征。沿用幼年体的物种辨识特征，"
        "去掉幼年比例，保留进化体专属特征到下一阶段。",
    ),
    "进化体": (
        "Draw only the evolved form of the same species. Start from the adult's recognizable anatomy and markings, then show a visible "
        "change in body shape or developed structures that fits the setting. A larger or recoloured adult alone does not qualify. "
        "Keep the silhouette distinct from both the ordinary adult and the juvenile.",
        "四个朝向都画同一只进化体。延续成年体的辨识特征和标志纹样，按设定改变体态或发育结构。"
        "仅放大或换色不算进化，剪影要能与普通成年体和幼年体区分。",
    ),
}


# Humanoid age versions (every humanoid character has these three by default; the adult is the identity anchor).
HUMAN_AGE_HINT = {
    "幼年": "This version is a young child of about 8-10 years in compact ~2.2-2.3 heads tall Octopath Traveler 2 child sprite proportions with short limbs and restrained 1x2 dark eyes (never babyfaced or candy-colored chibi).",
    "老年": "This version is an elderly person: grey or white hair, a slight stoop, a lined face, a fitting older outfit.",
}


# The look parameters of a design-sheet draw (handbook §59.32). Each is either locked to one value by the user (bible["look"]) or
# rolled per draw, avoiding what the character's last draws used. Without this the image model returns its one most typical figure
# every time. (key, label, [(value shown in the UI, wording sent to the image model)]); the height of a figure IS its head ratio.
LOOK_PARAMS: list[tuple[str, str, list[tuple[str, str]]]] = [
    ("sex", "性别", [("男", "male"), ("女", "female")]),
    ("age", "年龄", [("少年", "a teenager"), ("青年", "a young adult"), ("中年", "a middle-aged person"), ("老年", "an elderly person")]),
    ("ratio", "头身比", [("2.5 头身", "about 2.5-2.7 heads tall (authentic Octopath Traveler 2 / CotC compact JRPG sprite proportions: head taking ~38-42% of total height with sculpted hair volume, compact sturdy torso and layered shoulders, short arms ending at the waist/hips, short crisp legs taking ~24-28% of total height, grounded silhouette width-to-height roughly 0.54-0.60 — mature 16-bit JRPG aesthetic via restrained 1x2 pixel dark eyes and grounded layered medieval-fantasy attire, NEVER tall/lanky/skinny and NEVER cute candy-colored baby chibi)"), ("3 头身", "about 3 heads tall, a big head and short limbs"),
                       ("3.5 头身", "exactly 3.5 heads tall (compact head about 25-28% of total height, slender torso, full-length legs, crisp Octopath Traveler 2 JRPG sprite proportions — NOT chibi, NOT oversized head, NOT childish)"), ("4 头身", "about 4 heads tall")]),  # no taller: tall figures carry too much detail for the coarse sprite grid (§275)
    ("build", "体型", [("匀称", "average build"), ("壮实", "stocky and sturdy"), ("圆胖", "round and plump")]),
    ("hair_style", "发型", [("短发", "short hair"), ("长发", "long loose hair"), ("马尾", "a ponytail"), ("辫子", "braided hair"), ("卷发", "curly hair"), ("光头", "a shaved head"), ("短卷发", "a short curly cut"), ("双丸子", "two hair buns"), ("盘发", "hair pinned up in a bun"), ("斜刘海", "a long side-swept fringe"), ("爆炸头", "a big fluffy afro")]),
    ("hair_color", "发色", [("黑", "black"), ("棕", "brown"), ("金", "blond"), ("红", "red"), ("灰白", "grey-white"), ("奇异色", "an unusual colour such as teal or violet"), ("栗红", "chestnut auburn"), ("银白", "silver-white"), ("粉", "dusty pink"), ("蓝黑", "blue-black")]),
    ("skin", "肤色", [("偏浅", "fair skin"), ("中等", "tan skin"), ("偏深", "dark skin")]),
    ("tone", "主色调", [("绿", "deep green"), ("橙", "rust orange"), ("蓝", "dusty blue"), ("黄", "mustard yellow"), ("紫", "plum purple"), ("红", "dark red"), ("米白", "off-white and tan"), ("青绿", "teal"), ("赭石", "ochre brown"), ("藏青", "navy blue"), ("玫红", "dark rose")]),
    ("outfit", "装束", [("轻甲", "layered leather brigandine armour with shoulder pauldrons, buckled straps and a trimmed tunic"), ("布袍", "a layered fantasy cloth robe with a mantle collar, embroidered trim and a belted sash"), ("旅行斗篷", "a draped travelling cloak with a clasp over a layered vest, collared tunic and buckled belt"), ("工匠围裙", "a belted leather craftsman's apron with tool loops over a rolled-sleeve tunic and vest"), ("猎人皮甲", "a ranger's fur-trimmed leather vest, neck scarf, bracers and buckled utility belt"), ("厨师围裙", "a crisp layered cook's apron with neckerchief, vest and tall chef's cap"), ("长外套", "a tailored long buttoned traveller's coat with lapels, shoulder capelet and sash belt"), ("背带裤", "tailored suspenders over a collared shirt, neckerchief, waist pouch and cuffed boots"), ("束腰长裙", "a layered fantasy belted dress with bodice vest, contrast hem trim and sash"), ("学者长袍", "a scholar's layered mantle and long coat with wide cuffs, gold trim and waist sash"), ("水手装", "a nautical collared tunic with neckerchief, waist sash, rolled trousers and cuffed boots"), ("皮背心", "a buckled leather vest over a collared linen tunic with a woven waist sash and cuffed boots"), ("工装", "layered workshop tunic and vest with a multi-pouch tool belt and leather bracers"), ("厚毛衣", "a textured knit tunic under a trimmed vest with a draped scarf and belted trousers")]),
    # Nothing is held in the hands (a sprite must idle with a plain standing pose): only what is worn, so the draw never rolls a weapon or tool.
    ("carry", "随身物", [("背包", "a backpack worn on the back"), ("腰包", "a small pouch on the belt"), ("空手", "empty hands, nothing carried"), ("斜挎包", "a satchel across the chest")]),
    ("face", "面部特征", [("胡子", "a beard"), ("疤痕", "a facial scar"), ("眼镜", "round glasses"), ("无特别", "a plain face"), ("雀斑", "freckles"), ("圆脸", "a round cheerful face"), ("大眼睛", "big bright eyes"), ("浓眉", "bold eyebrows")]),
]
LOOK_KEYS = [k for k, _, _ in LOOK_PARAMS]
# §340: what a user may choose on the design-sheet screen. The head ratio is fixed (the craft text in _pixel_grid pins 2.5-2.7 heads; a
# user pick of 3 or 4 heads would contradict it) and the build has no "slim" (slim figures come out long-legged).
LOOK_UI_HIDDEN = {"ratio"}
# Mixing chibi and normal figures makes the cast look like different games and no per-character height can repair that, so a draw
# never rolls the head ratio; age and size differences come from the other rolls and from the world height (§279).
DEFAULT_RATIO = "2.5 头身"
_EN = {k: dict(opts) for k, _, opts in LOOK_PARAMS}

# Body form selects the relevant details. Empty choices leave the world description in charge.
CREATURE_COMMON = [
    ("creature_form", "形态", [("四足", "a quadrupedal body plan"), ("双足", "a bipedal creature body plan"),
                             ("飞行或悬浮", "a flying or hovering body plan"), ("软体", "a soft-bodied form")]),
    ("creature_build", "体态", [("轻巧", "a light, agile silhouette"), ("匀称", "balanced proportions"), ("敦实", "a compact, sturdy silhouette")]),
    ("creature_tone", "主色调", list(_EN["tone"].items())),
]
CREATURE_BY_FORM = {
    "四足": [
        ("ears", "耳形", [("尖耳", "pointed ears"), ("圆耳", "rounded ears"), ("垂耳", "drooping ears")]),
        ("tail", "尾型", [("蓬松长尾", "a long bushy tail"), ("细长尾", "a long slender tail"), ("短尾", "a short tail")]),
        ("markings", "纹样", [("斑点", "subtle spotted markings"), ("条纹", "subtle striped markings"), ("色块", "clear patches of colour")]),
    ],
    "飞行或悬浮": [
        ("wings", "翼型", [("羽翼", "feathered wings"), ("膜翼", "membranous wings"), ("虫翼", "insect wings"), ("无翼悬浮", "wingless hovering")]),
        ("hover", "悬浮姿态", [("平稳", "a level hovering pose"), ("轻微上扬", "a gently upward-tilted hovering pose")]),
    ],
    "软体": [
        ("surface", "表面", [("光滑", "a smooth surface"), ("半透明", "a translucent surface"), ("绒状", "a velvety surface")]),
    ],
}
CREATURE_PARAMS = [*CREATURE_COMMON, *(param for group in CREATURE_BY_FORM.values() for param in group)]
_CREATURE_EN = {key: dict(options) for key, _, options in CREATURE_PARAMS}


def is_creature(character: dict) -> bool:
    asset_class = character.get("asset_class", "")
    return asset_class.startswith("creature_") or asset_class == "flying"


def sheet_character_text(character: dict, source: str = "") -> str:
    """The design sheet is where the look is decided, so it gets only what the world says about the character (or what the user
    typed as the positive prompt), never the detailed design lists: those would make every draw the same."""
    bible = character["bible"]
    if (bible.get("sheet_prompt") or "").strip():
        text_ = bible["sheet_prompt"].strip()
    else:
        text_ = re.sub(r"[（(][a-z0-9_]+(?:/[a-z]+)?[)）]", "", source or "").strip()
        text_ = text_ or bible.get("idea") or bible.get("description") or character["name"]
    stage = character.get("variant_name")
    if stage and stage in {"幼年", "年少", "少年", "青年", "成年", "老年"} or (stage and is_creature(character) and stage != "默认"):
        age = {"幼年": "childhood", "年少": "teenage", "少年": "teenage", "青年": "young adult", "成年": "adult", "老年": "elderly"}.get(stage, stage)
        if is_creature(character):
            if stage not in CREATURE_LIFE_STAGES:
                text_ += f"\nCreature version: {character['name']} ({stage}). Draw its {age} form. "
                text_ += "Preserve its recognizable anatomy and markings while adapting its proportions for this version."
            details = (bible.get("description") or "").strip()
            if stage in CREATURE_LIFE_STAGES and not (bible.get("sheet_prompt") or "").strip() and details and details not in text_:
                text_ += f"\nDesign direction for this form: {details}"
        else:
            text_ += f"\nCharacter version: {age} ({stage}) of {character['name']}. Keep recognizable identity features; adapt proportions and outfit for this version."
            if stage in HUMAN_AGE_HINT:
                text_ += " " + HUMAN_AGE_HINT[stage]
    return text_


def creature_default_form(character: dict, source: str) -> str:
    if character["asset_class"] == "flying":
        return "飞行或悬浮"
    description = sheet_character_text(character, source)
    for form, pattern in (
        ("软体", r"软体|软泥|史莱姆|凝胶|\bslime\b"),
        ("四足", r"四足|狐狸|狐|猫|犬|狼|鹿|兔|马|\b(?:quadruped|fox|cat|wolf|deer|rabbit)\b"),
        ("双足", r"双足|两足|\bbiped\b"),
        ("飞行或悬浮", r"悬浮|漂浮|飞行|飞蛾|飞鸟|\b(?:flying|hovering)\b"),
    ):
        if re.search(pattern, description, re.I):
            return form
    return ""


def creature_look_config(character: dict, source: str) -> dict:
    def options(params):
        return [{"key": key, "label": label, "options": [name for name, _ in values]} for key, label, values in params]

    return {
        "default_form": creature_default_form(character, source),
        "common": options(CREATURE_COMMON),
        "by_form": {form: options(params) for form, params in CREATURE_BY_FORM.items()},
    }


def creature_variation(character: dict, source: str, locked: dict) -> dict:
    requested = locked.get("creature_form")
    form = requested if isinstance(requested, str) and requested in _CREATURE_EN["creature_form"] else creature_default_form(character, source)
    fields = {**locked, "creature_form": form}
    params = [*CREATURE_COMMON, *CREATURE_BY_FORM.get(form, [])]
    return {key: value for key, _, _ in params if isinstance(value := fields.get(key), str) and value in _CREATURE_EN[key]}


# What the world's own description of a character already pins down. Rolling such a parameter would contradict the text (a
# "少女" drawn as an old man, a smith without any craftsman's gear), so the draw leaves it to the description. Keywords, not parsing:
# a miss only means that parameter is rolled as before.
LOOK_PINS: dict[str, str] = {
    "sex": r"少女|女|姑娘|母|she|female|男|少年|父|he|male|man|boy",
    "age": r"少女|少年|孩|童|青年|中年|老|长者|teen|young|elder|child",
    "build": r"瘦|胖|壮|魁|矮|高大|slim|stocky|plump",
    "hair_style": r"长发|短发|马尾|辫|卷发|光头|秃",
    "hair_color": r"[金黑棕红银白灰紫青蓝绿]发|发色",
    "tone": r"[红橙黄绿青蓝紫灰棕米苔]色|米白|苔绿|藏青|赭石|青绿|玫红|浅蓝|深蓝|深绿|暗红",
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
        if key == "ratio":   # §340: one head ratio for the whole cast, always 3.5; an old lock of another ratio is ignored
            out[key] = DEFAULT_RATIO
            continue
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
    return ", ".join(options[key][v[key]] for options in (_EN, _CREATURE_EN) for key in options if v.get(key) in options[key])


def _variation_zh(variation: str) -> str:
    zh = variation
    for _, label, options in [*LOOK_PARAMS, *CREATURE_PARAMS]:
        for ui, en in sorted(options, key=lambda o: -len(o[1])):
            zh = zh.replace(en, f"{label}·{ui}")
    return zh.replace(", ", "，")
