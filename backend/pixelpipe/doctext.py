"""Plain text out of the document formats a world-building file may come in: txt / md / html / pdf (handbook §25)."""
from __future__ import annotations

import io
import json
import re
from html.parser import HTMLParser

EXTENSIONS = (".txt", ".md", ".markdown", ".html", ".htm", ".pdf")


class _Html(HTMLParser):
    BLOCKS = {"p", "div", "br", "li", "tr", "h1", "h2", "h3", "h4", "h5", "h6", "section", "article", "blockquote"}

    def __init__(self) -> None:
        super().__init__()
        self.parts: list[str] = []
        self.scripts: list[str] = []
        self._skip = 0
        self._in_script = False

    def handle_starttag(self, tag, attrs):
        if tag in ("script", "style", "noscript", "head"):
            self._skip += 1
            self._in_script = tag == "script"
        elif tag in self.BLOCKS:
            self.parts.append("\n")

    def handle_endtag(self, tag):
        if tag in ("script", "style", "noscript", "head"):
            self._skip = max(0, self._skip - 1)
            self._in_script = False
        elif tag in self.BLOCKS:
            self.parts.append("\n")

    def handle_data(self, data):
        if self._in_script:
            self.scripts.append(data)
        elif not self._skip:
            self.parts.append(data)


def _literals(js: str):
    """JSON object / array literals assigned to a variable (`const DATA = {...}`): pages like a world bible keep their
    real content there and render it with JavaScript, so the visible markup alone is nearly empty."""
    for m in re.finditer(r"(?:const|let|var)\s+(\w+)\s*=\s*([\[{])", js):
        i, depth, in_str, esc = m.end() - 1, 0, False, False
        for j in range(i, len(js)):
            c = js[j]
            if in_str:
                esc = (c == "\\" and not esc)
                if c == '"' and not esc:
                    in_str = False
            elif c == '"':
                in_str = True
            elif c in "[{":
                depth += 1
            elif c in "]}":
                depth -= 1
                if depth == 0:
                    try:
                        yield m.group(1), json.loads(js[i : j + 1])
                    except ValueError:
                        pass
                    break


def _flatten(obj, indent: int = 0) -> list[str]:
    pad = "  " * indent
    out: list[str] = []
    if isinstance(obj, dict):
        for k, v in obj.items():
            if isinstance(v, (dict, list)):
                inner = _flatten(v, indent + 1)
                if inner:
                    out += [f"{pad}{k}:"] + inner
            elif isinstance(v, str) and v.strip() and not v.startswith("data:") and len(v) < 2000:
                out.append(f"{pad}{k}: {v.strip()}")
            elif isinstance(v, (int, float)) and not isinstance(v, bool):
                out.append(f"{pad}{k}: {v}")
    elif isinstance(obj, list):
        for v in obj:
            if isinstance(v, (dict, list)):
                inner = _flatten(v, indent + 1)
                if inner:
                    out += [f"{pad}-"] + inner
            elif isinstance(v, str) and v.strip() and not v.startswith("data:") and len(v) < 2000:
                out.append(f"{pad}- {v.strip()}")
    return out


def _script_data(scripts: list[str]) -> str:
    blocks = []
    for name, obj in (lit for js in scripts for lit in _literals(js)):
        lines = _flatten(obj)
        if sum(len(x) for x in lines) > 300:
            blocks.append(f"[{name}]\n" + "\n".join(lines))
    return "\n\n".join(blocks)


def _decode(data: bytes) -> str:
    for enc in ("utf-8-sig", "gb18030"):
        try:
            return data.decode(enc)
        except UnicodeDecodeError:
            continue
    return data.decode("utf-8", errors="replace")


def extract_text(name: str, data: bytes) -> str:
    ext = "." + name.lower().rsplit(".", 1)[-1] if "." in name else ""
    if ext not in EXTENSIONS:
        raise ValueError(f"unsupported file type {ext or name!r}; use pdf, txt, md or html")
    if ext == ".pdf":
        from pypdf import PdfReader
        from pypdf.errors import PyPdfError

        try:
            text = "\n\n".join((p.extract_text() or "").strip() for p in PdfReader(io.BytesIO(data)).pages)
        except (PyPdfError, ValueError, KeyError) as e:
            raise ValueError(f"cannot read the pdf: {e}") from e
    elif ext in (".html", ".htm"):
        parser = _Html()
        parser.feed(_decode(data))
        text = "".join(parser.parts)
        embedded = _script_data(parser.scripts)
        if embedded:
            text += "\n\n" + embedded
    else:
        text = _decode(data)
    lines = [ln.rstrip() for ln in text.replace("\r", "").split("\n")]
    text = "\n".join(lines).strip()
    while "\n\n\n" in text:
        text = text.replace("\n\n\n", "\n\n")
    if not text:
        raise ValueError("no text could be extracted (a scanned pdf needs OCR first)")
    return text
