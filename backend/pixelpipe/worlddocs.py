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


def apply_edits(docs: dict[str, str], edits: list[dict]) -> tuple[dict[str, str], list[str]]:
    """Apply the Agent's find / replace edits to the slim documents. An edit that cannot be placed exactly is skipped with a warning;
    a document whose edits would break its embedded data (an HTML page's `const DATA = {...}`) keeps none of them."""
    out, warnings = dict(docs), []
    for e in edits:
        name, find, rep, why = e.get("doc", ""), e.get("find", ""), e.get("replace", ""), e.get("reason", "")
        label = f"「{why}」" if why else ""
        if name not in out:
            warnings.append(f"跳过一处改动{label}：没有叫 {name} 的文档")
        elif not find or out[name].count(find) != 1:
            warnings.append(f"跳过 {name} 的一处改动{label}：要替换的原文" + ("没有找到" if not find or find not in out[name] else "出现了不止一次"))
        elif CATALOG_START in find or CATALOG_END in find:
            warnings.append(f"跳过 {name} 的一处改动{label}：资产档案由设定集生成，不能直接改")
        elif sorted(_TOKEN.findall(find)) != sorted(_TOKEN.findall(rep)):
            warnings.append(f"跳过 {name} 的一处改动{label}：会丢掉文档里的内嵌图片或样式")
        else:
            out[name] = out[name].replace(find, rep)
    for name in docs:
        if out[name] != docs[name] and is_html(name):
            before = {n for n, _ in _literals(docs[name])}
            if not before <= {n for n, _ in _literals(out[name])}:
                warnings.append(f"{name} 的改动会让页面里的数据（{'、'.join(sorted(before))}）无法解析，已全部放弃")
                out[name] = docs[name]
    return out, warnings


def catalog_markdown(rows: list[dict]) -> str:
    """The catalogue as markdown: races / factions, then one section per shelf with "名称（id）：一句话"."""
    races = sorted({r["race"] for r in rows if r.get("race")})
    out = ["### 种族与势力", "、".join(races) if races else "（无）"]
    for cat, label in CATEGORY_LABEL.items():
        items = [r for r in rows if (r.get("category") or "") == cat]
        if items:
            out += ["", f"### {label}", *[f"- {r['name']}（{r['id']}）" + (f"：{r['idea']}" if r.get("idea") else "") for r in items]]
    loose = [r for r in rows if (r.get("category") or "") not in CATEGORY_LABEL]
    if loose:
        out += ["", "### 未分类", *[f"- {r['name']}（{r['id']}）" + (f"：{r['idea']}" if r.get("idea") else "") for r in loose]]
    return "\n".join(out)


def _catalog_html(rows: list[dict]) -> str:
    """The catalogue as a collapsed block in the page, one element per line so the review diff reads line by line."""
    parts, in_list = [], False
    for line in catalog_markdown(rows).split("\n"):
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


def splice_catalog(name: str, text: str, rows: list[dict]) -> str:
    """Write the catalogue between its markers, replacing the old one; a first catalogue goes at the end of the document
    (in an HTML page: before its footer / </main> / </body>, so it stays inside the visible page)."""
    block = (f"{CATALOG_START}\n{_catalog_html(rows)}\n{CATALOG_END}" if is_html(name)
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
