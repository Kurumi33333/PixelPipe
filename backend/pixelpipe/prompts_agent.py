"""Every prompt sent to the Codex text agent, in one place (image prompts are compiled in prompts.py).

A new prompt goes here as a named constant and is sent through `codex.ask_json`; see codex.py and tests/test_codex_gateway.py.
"""


# --- from agent.py ---

BIBLE_PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}Asset template: {template_label} ({template_desc})
Character name: {name}
Creator's idea: {idea}

Write the character bible used in every image prompt for this character:
- description: one English sentence, fuzzy style guidance (e.g. "a cheerful young ranger"), no pixel numbers.
- key_features: 3-6 short visual traits that must be identical in every animation frame; name the side for one-sided items (e.g. "short sword on the left hip").
- forbidden: things the model tends to add but must not (extra weapons, hats, shields, extra characters...).
- proportions: ALWAYS write "2.5-2.7 heads tall (Octopath Traveler 2 compact sprite proportions: head ~40% of height, sturdy compact torso, short arms and short legs)" (the project's single body standard; do not vary the head ratio per character), plus hands/feet if useful.
- outfit: each garment with cut, material and a hex colour. accessories: held items / ornaments with colour and side.
- palette: 6-10 named colours with hex covering skin, hair, every garment and accessory; avoid reserved colours unless the idea needs them.
This is the character design sheet spec: it is pasted into every image prompt so all drawings converge on one design.
Keep it consistent with the project's world and style. English only.
"""

SPLIT_PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}Asset templates (pick one per character):
{templates}

Below is a setting document that describes several characters / creatures. Split it into one entry per distinct
character that needs game art. Skip places, items, factions and lore that are not a character. For each character write
the full design spec used in every image prompt (english): description, key_features, forbidden, proportions, outfit,
accessories, palette (6-10 named colours with hex). Keep everything the document states; invent only what is missing,
consistent with the document and the project's style. `idea` is a one-sentence summary; `name` is the document's name.
At most {limit} characters.

--- DOCUMENT ---
{text}
--- END ---
"""


# --- from rosterplan.py ---

ROSTER_PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}
Asset templates (pick one per entry):
{templates}
Library shelves (category): {categories}

Current asset roster (id | name | template | category | race | idea):
{roster}
{docs}
Task: {task}

Rules:
- `add`: new entries only; never repeat an id or a name that is already in the roster. In analysis mode these are candidates, not saved entries. `remove`: only ids from the roster.
- Every entry needs the right shelf (category) and race / species / faction (empty only when it has none).
- `update`: identify category / race corrections for existing entries when they are missing or wrong; leave correct ones out. In analysis mode these are suggestions only.
- `summary`: tell the user what this task found or proposes; distinguish analysis findings from changes that will be written.
{edit_rules}"""

EDIT_RULES = """- `edits`: the world documents are the source of truth and must describe the roster after this change. For every added asset,
  write its setting into the place where it belongs (its race, region or creature chapter ...), in the document's own language,
  tone, structure and markup: an HTML page gets HTML in the same classes as its neighbours; a page that keeps its content in a
  JSON object inside <script> (`const DATA = {{...}}`) gets a new item in that JSON, valid JSON, same keys as its siblings. For
  every removed asset, delete or rewrite the passages about it so nothing points at it any more.
- Each edit replaces `find` with `replace`. `find` is copied character for character from the document and occurs in it exactly
  once: long enough to be unique, otherwise as short as possible. Prefer inserting next to an existing sibling (find the end of the
  sibling, replace with the sibling's end plus the new item). Change nothing unrelated.
- Tokens like ⟦内嵌资源 3⟧ stand for embedded images and styles: keep every one exactly as it is, never inside `find` unless also in
  `replace`. Never touch the asset catalogue between {start} and {end}: it is generated from the roster.
"""

NO_EDITS = ("- `edits`: leave empty because this task does not edit world prose. The generated asset catalogue is rebuilt from the roster, "
            "so its source document file may change.\n"
            "- `summary`: describe the roster changes and state that the generated catalogue is updated; never say the world document is unchanged.\n")

ANALYSIS_RULES = ("- This is a read-only analysis. `add` contains candidate assets and `update` contains classification suggestions; "
                  "they are not changes that have been applied. Keep `remove` and `edits` empty. Do not claim any roster entry or "
                  "world document was changed.\n"
                  "- `summary`: describe the findings as candidates and suggestions, and say that nothing was written.\n")

TASKS = {
    "analyze": ("Read the world text and identify assets the game may need art for that are NOT yet in the roster: races and "
                "their typical members (villagers, soldiers, nobles ...), named characters, creatures and monsters, buildings, plants, "
                "scene props. Return them as candidate entries (at most {limit}); suggest category / race corrections for existing "
                "entries when needed. This is analysis only: do not add, remove, or modify roster entries or world documents. "
                "Do not invent things the world does not support."),
    "add": "Add what the user asks for (at most {limit} entries), and write each one into the world documents. The user's request:\n{request}",
    "remove": ("Remove these entries from the roster: {ids}. {request}\n"
               "Delete or rewrite what the world documents say about them, and explain in `summary` what else mentioned them."),
}

EDIT_PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project art style: {style}
{world}
{docs}
Task: {task}

Rules:
- `edits`: rewrite only the passages that belong to this one character / entry; change nothing else. Every edit replaces `find`
  with `replace`; `find` is copied character for character from that document and occurs in it exactly once.
- Tokens like ⧈内嵌资源 3⧉ stand for embedded images and styles: keep every one exactly as it is. Never touch the asset catalogue
  between {start} and {end}: it is generated from the roster.
- `summary`: 2-4 sentences for the user, in the world's language: what changed in the text.
"""

EDIT_TASK = ("The user edited the character `{name}` on its character card. New setting (field: value):\n{vibe}\n"
             "Rewrite the passages that describe it so the documents agree with it. Keep the rest of the passage intact.{height}")

ASSET_EDIT_TASK = ("The user edited the asset `{name}` in the asset roster. New setting (field: value):\n{vibe}\n"
                  "Rewrite only passages that describe this asset so the documents agree with it. Keep every other passage intact. "
                  "Do not edit the generated asset catalogue; the application updates that atomically with the roster.")

DELETE_TASK = ("The character `{name}` is being deleted for good. Delete or rewrite every passage about it so nothing points at it\n"
               "any more, and list in `summary` what else mentioned it. A block that is given over to it — a whole line, `<li>`,\n"
               "`<tr>`, `<p>` or paragraph that begins with its name or id (「走查角色（char）：…」) — is deleted whole; a sentence\n"
               "that only mentions it in passing is rewritten, not removed. These passages mention it now:\n{refs}")

ASSET_DELETE_TASK = ("The unbuilt asset `{name}` should be removed from this world's setting. Delete its dedicated passages and rewrite any\n"
                     "passing mentions so the world no longer refers to it. A block given over to it — a whole line, `<li>`, `<tr>`,\n"
                     "`<p>` or paragraph that begins with its name or id — is deleted whole; a sentence that only mentions it in\n"
                     "passing is rewritten, not removed. Do not edit the generated asset catalogue; the application updates it\n"
                     "atomically with the asset list.")


# --- from effects_generate.py ---

FX_REQUEST = """You write ONE pixelfx effect module (JavaScript, no dependencies) for a pixel-art game. The guide below is the library's own
authoring guide: follow it (meta + draw, the painter API, the two buffers, palettes via fit(o.palette, n), seeded randomness, loop vs one-shot).

Where the file lives: `src/fx/custom/<name>.js` inside the pixelfx checkout, so it imports the library as `"../../core/index.js"`, and it may
reuse any stock effect or helper by relative path, e.g. `import * as fireball from "../fire/fireball.js"` or `import {{ noiseFor }} from "../fire/_lib.js"`.
Reusing and wrapping a stock effect (moving it, resizing it, combining two) is encouraged when it gives a better result than drawing from scratch.
The game's characters are drawn about 64-90 px high, effects are authored for a 24x38 px figure and enlarged by whole numbers, so keep
`meta.size` modest and the pixels crisp. Every effect must have a complete `meta` (name, desc, tags, size, origin, duration, loop, fps, bg, options with a
`palette` ramp dark to bright and a `seed`). Looping effects (auras, flames) must loop seamlessly; one-shots (hits, bursts, projectiles) must
start and end clean (nothing left on screen at the last frame).

Choose `category` from exactly these ids: {categories}.
Stock effects you can reuse or learn from (id: name): {stock}

{base}Request from the user: {prompt}

Reply with JSON only: {{"name": a short title in the user's language, "category": one id from the list, "tags": 3-8 lowercase english words, "code": the complete module source}}.

=== pixelfx authoring guide ===
{guide}
"""

FX_REVIEW = """Here is the contact sheet (frames laid out left to right, top to bottom) of the effect you wrote for this request: {prompt}

Look at it as an animator would: does it read clearly at that size, is the motion right, does it loop or finish cleanly, is anything cut off at
the edges of `meta.size`, are the colours well chosen? If it is good, return the SAME code. If not, return an improved complete module.
Same reply format as before. Your current code:

{code}
"""

FX_FIX = """The module you wrote does not load. The error was:

{error}

Return the corrected complete module, same reply format as before. Your code:

{code}
"""

# --- from generation.py (wrapper that makes the Codex image tool use our prompt verbatim) ---
VERBATIM = ("Call your built-in image generation tool exactly ONCE, then reply \"done\" and stop. The tool's `prompt` argument must be EXACTLY the text "
            "between the markers below, character for character: do not translate, shorten, reorder or add anything (attach the reference "
            "images the way the tool allows). The generated image may not be shown back to you; that is expected. Do NOT call the tool again, "
            "do NOT retry. Do NOT run any shell commands, do NOT read, write, copy or move any files.\n<<<PROMPT\n{body}\nPROMPT>>>")

TEXTURE_CLASSIFY = """Inspect the attached 2D game texture image and classify it for a pixel-art / HD-2D RPG project.

Naming rules for `name_en` (strictly lowercase snake_case ASCII, max 36 chars, NO file extension, NO `_d` or `_n` suffix):
- Roads / paving: `road_*` (e.g. `road_flagstone`, `road_brick_moss`, `road_gravel`)
- Natural ground / turf / soil: `grass_*`, `soil_*`, `dirt_*`, `moss_*`, `sand_*`, `snow_*`
- Cliffs / rocks / boulders: `cliff_*`, `boulder_*`, `rock_*`
- Walls / masonry / steps: `wall_*`, `steps_*`
- Wood / roof / props: `wood_*`, `roof_*`, `prop_*`

Return JSON only matching the schema:
- `category_en`: short English category (`road`, `ground`, `cliff`, `wall`, `steps`, `wood`, `roof`, `other`)
- `category_zh`: concise Chinese category label (e.g. `道路铺装`, `自然草地`, `岩壁石块`, `砌石墙面`)
- `candidates`: 3 to 4 distinct naming options, each with `name_en` (strict snake_case English) and `label_zh` (natural Chinese description for the user to pick from).
"""
