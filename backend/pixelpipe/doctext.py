"""Plain text out of the document formats a world-building file may come in: txt / md / html / pdf (handbook §25)."""
from __future__ import annotations

import io
from html.parser import HTMLParser

EXTENSIONS = (".txt", ".md", ".markdown", ".html", ".htm", ".pdf")


class _Html(HTMLParser):
    BLOCKS = {"p", "div", "br", "li", "tr", "h1", "h2", "h3", "h4", "h5", "h6", "section", "article", "blockquote"}

    def __init__(self) -> None:
        super().__init__()
        self.parts: list[str] = []
        self._skip = 0

    def handle_starttag(self, tag, attrs):
        if tag in ("script", "style", "noscript", "head"):
            self._skip += 1
        elif tag in self.BLOCKS:
            self.parts.append("\n")

    def handle_endtag(self, tag):
        if tag in ("script", "style", "noscript", "head"):
            self._skip = max(0, self._skip - 1)
        elif tag in self.BLOCKS:
            self.parts.append("\n")

    def handle_data(self, data):
        if not self._skip:
            self.parts.append(data)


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
    else:
        text = _decode(data)
    lines = [ln.rstrip() for ln in text.replace("\r", "").split("\n")]
    text = "\n".join(lines).strip()
    while "\n\n\n" in text:
        text = text.replace("\n\n\n", "\n\n")
    if not text:
        raise ValueError("no text could be extracted (a scanned pdf needs OCR first)")
    return text
