"""Editing the uploaded world documents themselves (handbook §43): roster changes rewrite the source files, reviewed as a diff.

The Agent never sees a document whole: embedded images (data: URIs) and big <style> blocks are swapped for ⟦内嵌资源 N⟧ tokens,
so a 1.4 MB world bible becomes ~30 KB of markup and text. Its edits are exact find / replace pairs on that slim view; they are
checked here (unique anchor, tokens kept, embedded JSON still parses) and the tokens are put back when the file is written.
The asset catalogue at the end of the main document is generated from the roster, never written by the Agent.
"""
from __future__ import annotations

import codecs
import difflib
import hashlib
import html
import re

from .doctext import _literals

EDITABLE = (".md", ".markdown", ".txt", ".html", ".htm")
CATALOG_START, CATALOG_END = "<!-- asset-catalog:start -->", "<!-- asset-catalog:end -->"
CATALOG_TITLE = "资产档案（PixelPipe 按资产设定集生成，改动经审核）"
CATEGORY_LABEL = {"character": "人物", "creature": "生物", "building": "建筑", "plant": "植物", "prop": "场景道具", "decal": "贴花与天空"}

_TOKEN = re.compile(r"⟦内嵌资源 (\d+)⟧")
_BULKY = re.compile(r"data:[\w.+/-]+;base64,[A-Za-z0-9+/=]{200,}|<style\b[^>]*>[\s\S]{500,}?</style>", re.I)


def is_editable(name: str) -> bool:
    return name.lower().endswith(EDITABLE)


def is_html(name: str) -> bool:
    return name.lower().endswith((".html", ".htm"))


def sha(data: bytes | str) -> str:
    return hashlib.sha1(data.encode("utf-8") if isinstance(data, str) else data).hexdigest()


def decode(data: bytes) -> tuple[str, dict]:
    """The document's text with \\n line ends, and how to write it back the way it came (encoding, BOM, CRLF)."""
    for enc in ("utf-8-sig" if data.startswith(codecs.BOM_UTF8) else "utf-8", "gb18030"):
        try:
            text = data.decode(enc)
            break
        except UnicodeDecodeError:
            continue
    else:
        raise ValueError("the document is neither UTF-8 nor GB18030 text")
    return text.replace("\r\n", "\n"), {"enc": enc, "crlf": "\r\n" in text}


def encode(text: str, fmt: dict) -> bytes:
    return (text.replace("\n", "\r\n") if fmt["crlf"] else text).encode(fmt["enc"])


def slim(text: str) -> tuple[str, list[str]]:
    """The document with its bulky embedded parts replaced by numbered tokens, and the parts in token order."""
    keep: list[str] = []

    def sub(m: re.Match) -> str:
        keep.append(m.group(0))
        return f"⟦内嵌资源 {len(keep) - 1}⟧"

    return _BULKY.sub(sub, text), keep


def unslim(text: str, keep: list[str]) -> str:
    found = [int(n) for n in _TOKEN.findall(text)]
    if sorted(found) != list(range(len(keep))):
        raise ValueError("an edit lost or duplicated an embedded resource token")
    return _TOKEN.sub(lambda m: keep[int(m.group(1))], text)


def fill(text: str, keep: list[str]) -> str:
    """Like `unslim`, but for showing only: a token whose resource is gone (the file was replaced since) becomes empty."""
    return _TOKEN.sub(lambda m: keep[int(m.group(1))] if int(m.group(1)) < len(keep) else "", text)


def strip_catalog(text: str) -> str:
    """The document as the Agent reads and edits it: the generated catalogue is emptied (it is the roster again, and its names
    would make anchors ambiguous); the empty markers keep its place for `splice_catalog`."""
    if CATALOG_START in text and CATALOG_END in text:
        return text[: text.index(CATALOG_START)] + CATALOG_START + CATALOG_END + text[text.index(CATALOG_END) + len(CATALOG_END):]
    return text


# A block of a document that is given over to one thing: a list item, a table row, a paragraph, a heading, a line.
_UNIT_TAG = re.compile(r"<(li|tr|p|h[1-6]|dt|dd|td|summary|figcaption)\b[^>]*>(.*?)</\1\s*>", re.I | re.S)
_OPEN_TAG = re.compile(r"<[^>\n]{0,300}>")
_UNIT_LEAD = "-*•·#>| \t\u3000"


def _unit_head(fragment: str, keys: list[str]) -> bool:
    """Does this block begin with one of the keys (a character's name or id), markup aside? "钟守是灯塔的看守。" and
    "走查角色（char）：…" do; "谷里的人都认识钟守。" does not (§280 B)."""
    s = html.unescape(_OPEN_TAG.sub("", fragment)).strip().lstrip(_UNIT_LEAD).strip()
    for k in keys:
        if not s.startswith(k):
            continue
        rest = s[len(k):]
        if k.isascii():   # an id ends where the ascii word ends: `char` must not match `char_2`
            if not rest or not (rest[0].isascii() and (rest[0].isalnum() or rest[0] == "_")):
                return True
        elif len(k) >= 2 or not rest or not rest[0].isalnum():   # a one-letter name needs a break behind it (钟 vs 钟楼)
            return True
    return False


def own_units(text: str, keys: list[str], html_page: bool = False) -> list[str]:
    """The blocks of a document that belong to one character: a whole list item, table row, paragraph or line beginning
    with its name or id (「走查角色（char）：…」, 「钟守是灯塔的看守。」). A sentence that merely mentions the name is not one
    of them. Only blocks occurring exactly once come back: they can be used as find anchors (§280 B)."""
    keys = sorted({k.strip() for k in keys if k and k.strip()}, key=len, reverse=True)   # longest first: 主角·幼年 before 主角
    if not keys:
        return []
    anchors: list[str] = []
    spans: list[tuple[int, int]] = []
    if html_page:
        for m in _UNIT_TAG.finditer(text):
            if not _unit_head(m.group(2), keys):
                continue
            a, b = m.span()
            start = text.rfind("\n", 0, a) + 1          # an element on a line of its own goes with its line, indentation and
            end = text.find("\n", b)                     # line end included, so no blank line is left behind
            end = len(text) if end < 0 else end
            alone = not text[start:a].strip() and not text[b:end].strip()
            anchors.append(text[start:end + 1] if alone and end < len(text) else (text[start:end] if alone else m.group(0)))
            spans.append((start, end))
    pos = 0
    for line in text.split("\n"):
        head, pos = pos, pos + len(line) + 1
        if any(a <= head < b for a, b in spans):          # inside an element that is handled whole
            continue
        if _unit_head(line, keys):
            anchors.append(line + "\n" if line + "\n" in text else line)
    out: list[str] = []
    for anchor in anchors:
        if not anchor.strip() or _TOKEN.search(anchor) or text.count(anchor) != 1:
            continue   # nothing to take, an embedded image inside it, or not addressable on its own
        if any(anchor != other and anchor in other for other in anchors):
            continue   # part of a bigger block that goes as well
        if anchor not in out:
            out.append(anchor)
    return out


def edit_problem(docs: dict[str, str], edit: dict) -> str | None:
    """Why one find / replace edit cannot be placed on these (slim) documents; None when it can. The anchor is looked up in the
    documents as they are now, so a proposal is checked against reality instead of a snapshot (§280 D)."""
    name, find, rep = edit.get("doc", ""), edit.get("find", ""), edit.get("replace") or ""
    if name not in docs:
        return f"没有叫 {name} 的文档"
    text = docs[name]
    if not find or find not in text:
        return "要替换的原文没有找到"
    if text.count(find) > 1:
        return "要替换的原文出现了不止一次"
    if CATALOG_START in find or CATALOG_END in find:
        return "资产档案由设定集生成，不能直接改"
    if sorted(_TOKEN.findall(find)) != sorted(_TOKEN.findall(rep)):
        return "会丢掉文档里的内嵌图片或样式"
    if is_html(name):
        before = {n for n, _ in _literals(text)}
        if not before <= {n for n, _ in _literals(text.replace(find, rep))}:
            return f"{name} 的改动会让页面里的数据（{'、'.join(sorted(before))}）无法解析"
    return None


def apply_one(docs: dict[str, str], edit: dict) -> tuple[dict[str, str], str | None]:
    """Apply a single edit. The documents come back untouched when it cannot be placed, with the reason: one bad anchor never
    takes the other edits down with it."""
    why = edit_problem(docs, edit)
    if why:
        return docs, why
    out = dict(docs)
    out[edit["doc"]] = out[edit["doc"]].replace(edit["find"], edit.get("replace") or "", 1)
    return out, None


def apply_edits(docs: dict[str, str], edits: list[dict]) -> tuple[dict[str, str], list[str]]:
    """Apply the Agent's find / replace edits to the slim documents. An edit that cannot be placed exactly is skipped with a warning;
    a document whose edit would break its embedded data (an HTML page's `const DATA = {...}`) keeps that edit out."""
    out, warnings = dict(docs), []
    for e in edits:
        new, why = apply_one(out, e)
        label = f"「{e.get('reason')}」" if e.get("reason") else ""
        if why:
            warnings.append(f"跳过 {e.get('doc') or '一处'} 的改动{label}：{why}")
        else:
            out = new
    return out, warnings


def catalog_markdown(rows: list[dict]) -> str:
    """The catalogue as markdown: races / factions, then one section per shelf with "名称（id）：一句话"."""
    return catalog_markdown_with_races(rows)


def catalog_markdown_with_races(rows: list[dict], extra_races: list[str] | tuple[str, ...] = ()) -> str:
    """Keep unlinked race tags from an older generated catalogue while known roster rows are being reconciled."""
    races = sorted({*(r["race"] for r in rows if r.get("race")), *extra_races})
    out = ["### 种族与势力", "、".join(races) if races else "（无）"]
    for cat, label in CATEGORY_LABEL.items():
        items = [r for r in rows if (r.get("category") or "") == cat]
        if items:
            out += ["", f"### {label}", *[f"- {r['name']}（{r['id']}）" + (f"：{r['idea']}" if r.get("idea") else "") for r in items]]
    loose = [r for r in rows if (r.get("category") or "") not in CATEGORY_LABEL]
    if loose:
        out += ["", "### 未分类", *[f"- {r['name']}（{r['id']}）" + (f"：{r['idea']}" if r.get("idea") else "") for r in loose]]
    return "\n".join(out)


def _catalog_html(rows: list[dict], extra_races: list[str] | tuple[str, ...] = ()) -> str:
    """The catalogue as a collapsed block in the page, one element per line so the review diff reads line by line."""
    parts, in_list = [], False
    for line in catalog_markdown_with_races(rows, extra_races).split("\n"):
        if line.startswith("- ") != in_list:
            in_list = not in_list
            parts.append('<ul style="margin:0;padding-left:1.3em">' if in_list else "</ul>")
        if line.startswith("### "):
            parts.append(f'<h4 style="margin:14px 0 6px">{html.escape(line[4:])}</h4>')
        elif line.startswith("- "):
            parts.append(f"<li>{html.escape(line[2:])}</li>")
        elif line:
            parts.append(f"<p>{html.escape(line)}</p>")
    if in_list:
        parts.append("</ul>")
    return "\n".join([
        '<details class="pixelpipe-asset-catalog" style="margin:28px 0;padding:14px 18px;border:1px solid rgba(127,127,127,.35);border-radius:12px">',
        f'<summary style="cursor:pointer;font-weight:600">{CATALOG_TITLE}</summary>', *parts, "</details>"])


def parse_catalog(name: str, text: str) -> tuple[list[dict], list[str]]:
    """Read an HTML catalogue, preserving hand-edited entries even when they have no pipeline ID."""
    if not is_html(name):
        raise ValueError("只能安全读取 HTML 格式的既有资产档案")
    if text.count(CATALOG_START) != 1 or text.count(CATALOG_END) != 1:
        raise ValueError("文档中的资产档案标记不完整")
    start = text.index(CATALOG_START) + len(CATALOG_START)
    end = text.index(CATALOG_END)
    if end < start:
        raise ValueError("文档中的资产档案标记顺序错误")
    block = text[start:end]
    reverse = {label: key for key, label in CATEGORY_LABEL.items()}
    rows, races = [], []
    section: str | None = None
    race_section = False
    # HTML elements need not occupy separate lines. Check the gaps too: silently skipping
    # an unrecognised part would lose it when splice_catalog rebuilds the catalogue.
    elements = re.finditer(r"<(?P<tag>h4|p|li|summary)\b[^>]*>(?P<body>.*?)</(?P=tag)\s*>|</?(?:details|ul)\b[^>]*>",
                           block, re.I | re.S)
    end = 0
    for element in elements:
        if block[end:element.start()].strip():
            raise ValueError("资产档案里有无法识别的内容，不能安全保留")
        end = element.end()
        tag = (element.group("tag") or "").lower()
        if tag in ("", "summary"):
            continue
        body = element.group("body")
        if _OPEN_TAG.search(body):
            raise ValueError("资产档案里有无法识别的内容，不能安全保留")
        content = html.unescape(body).strip()
        if tag == "h4":
            label = content
            race_section = label == "种族与势力"
            section = reverse.get(label)
            if not race_section and section is None:
                raise ValueError(f"资产档案里有无法识别的类别：{label}")
            continue
        if race_section:
            if tag != "p":
                raise ValueError("资产档案里的种族与势力格式不完整")
            races.extend(tag.strip() for tag in re.split(r"[、，,]", content) if tag.strip() and tag.strip() != "（无）")
            race_section = False
            continue
        if tag != "li" or not section:
            raise ValueError("资产档案里有无法识别的内容，不能安全保留")
        head, *description = re.split(r"[：:]", content, maxsplit=1)
        identity = re.fullmatch(r"(.+?)[（(]([^（）()]+)[）)]", head.strip(), re.S)
        entry_name = (identity.group(1) if identity else head).strip()
        annotation = identity.group(2).strip() if identity else ""
        idea = re.sub(r"\s*\n\s*", " ", description[0]).strip() if description else ""
        if not entry_name or not re.search(r"[^\W_]", entry_name):
            raise ValueError("资产档案条目缺少可识别的名称或 ID")
        if annotation and re.fullmatch(r"[a-zA-Z0-9_-]+", annotation):
            rid = annotation
        else:
            # Stable across analyses and catalogue rewrites; never infer a translated name.
            rid = f"catalog_{sha(entry_name)[:16]}"
            if annotation:
                idea = f"{annotation}；{idea}" if idea else annotation
        rows.append({"name": entry_name, "id": rid, "idea": idea,
                     "category": section, "race": "", "template": ""})
    if block[end:].strip():
        raise ValueError("资产档案里有无法识别的内容，不能安全保留")
    ids = [row["id"] for row in rows]
    if len(ids) != len(set(ids)):
        raise ValueError("资产档案里有重复 ID，不能安全重建")
    return rows, list(dict.fromkeys(races))


def catalog_entries(state: dict[str, dict]) -> list[dict]:
    """Return legacy catalogue entries found in the current documents, without touching the files."""
    out = []
    for name, doc in state.items():
        if CATALOG_START in doc["slim"] or CATALOG_END in doc["slim"]:
            entries, _ = parse_catalog(name, doc["slim"])
            out.extend(entries)
    return out


def splice_catalog(name: str, text: str, rows: list[dict], *, preserve_catalog: str | None = None,
                   remove_ids: set[str] | None = None, preserve_existing: bool = True) -> str:
    """Write the catalogue between its markers, replacing the old one; a first catalogue goes at the end of the document
    (in an HTML page: before its footer / </main> / </body>, so it stays inside the visible page)."""
    source = preserve_catalog if preserve_catalog is not None else text
    legacy, races = ([], [])
    if preserve_existing and (CATALOG_START in source or CATALOG_END in source):
        legacy, races = parse_catalog(name, source)
    merged = {r["id"]: r for r in legacy if r["id"] not in (remove_ids or set())}
    merged.update({r["id"]: r for r in rows})
    ordered = [r for r in legacy if r["id"] in merged]
    known = {r["id"] for r in ordered}
    ordered.extend(r for r in rows if r["id"] not in known)
    ordered = [merged[r["id"]] for r in ordered]
    block = (f"{CATALOG_START}\n{_catalog_html(ordered, races)}\n{CATALOG_END}" if is_html(name)
             else f"{CATALOG_START}\n## {CATALOG_TITLE}\n\n{catalog_markdown(rows)}\n{CATALOG_END}")
    if CATALOG_START in text and CATALOG_END in text:
        a, b = text.index(CATALOG_START), text.index(CATALOG_END) + len(CATALOG_END)
        return text[:a] + block + text[b:]
    if is_html(name):
        for anchor in ("<footer", "</main>", "</body>"):
            i = text.find(anchor)
            if i >= 0:
                start = text.rfind("\n", 0, i) + 1   # on lines of its own, so the anchor's line stays untouched in the diff
                return (text[:start] + block + "\n" + text[start:]) if not text[start:i].strip() else (text[:i] + "\n" + block + "\n" + text[i:])
    return (text.rstrip() + "\n\n" if text.strip() else "") + block + "\n"


def primary(names: list[str], texts: dict[str, str]) -> str:
    """The document that carries the catalogue: the one already holding it, else the biggest by text (not by embedded images)."""
    held = [n for n in names if CATALOG_START in texts[n]]
    return held[0] if held else max(names, key=lambda n: len(slim(texts[n])[0]))


def rewrite(texts: dict[str, str], edits: list[dict], rows: list[dict], added: list[str] = (), removed: list[str] = ()) -> tuple[list[dict], list[str]]:
    """The documents after a roster change, in slim form: the Agent's edits, then the catalogue regenerated from the roster
    after the change (`rows`). Returns only the documents that change, as {name, before, after}, plus warnings for the reviewer
    (edits that could not be placed, added assets the prose never mentions, removed ones it still does)."""
    if not texts:
        return [], ["世界观里没有可编辑的文档（md / txt / html），这次只改资产设定集"]
    slims = {n: slim(t)[0] for n, t in texts.items()}
    out, warnings = apply_edits({n: strip_catalog(s) for n, s in slims.items()}, edits)
    main = primary(list(texts), texts)
    docs = []
    for n in texts:
        after = splice_catalog(n, out[n], rows) if n == main or CATALOG_START in slims[n] else out[n]
        if after != slims[n]:
            docs.append({"name": n, "before": slims[n], "after": after})
    if edits or added or removed:
        prose = "\n".join(strip_catalog(out[n]) for n in texts)
        warnings += [f"「{a}」没有写进世界观正文，只在资产档案里" for a in added if a not in prose]
        warnings += [f"世界观正文里还提到「{r}」" for r in removed if r in prose]
    return docs, warnings


def _display_lines(text: str) -> list[str]:
    """Lines for the review diff: long markup / JSON lines are broken between tags and between objects so a change shows on its own."""
    out = []
    for ln in text.splitlines():
        out += re.split(r"(?<=>)(?=<)|(?<=\},)\s*(?=\{)|(?<=\],)\s*(?=\")", ln) if len(ln) > 160 else [ln]
    return out


def diff(name: str, before: str, after: str) -> list[str]:
    return list(difflib.unified_diff(_display_lines(before), _display_lines(after), f"{name}（现在）", f"{name}（采用后）", n=2, lineterm=""))
