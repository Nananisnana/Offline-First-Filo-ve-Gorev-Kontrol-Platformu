"""Raporu üretir: bolumler/*.md + ADR'ler → rapor.docx ve rapor.pdf.

Gerekenler: pandoc (3.x), LibreOffice (soffice) ve LibreOffice'in Python UNO köprüsü (python3 -c "import uno").
Kullanım (repo kökünden): python3 docs/report/build.py

Adımlar:
1. Bölümler ve docs/adr/*.md (Ek A) tek bir Markdown'da birleştirilir.
2. pandoc'un varsayılan reference.docx'i biçimlenir (A4, Calibri, başlıklar, tablo çizgileri, sayfa numarası).
3. pandoc → docx; son bölüm A4 yapılır, tablolar yazı alanına yayılır, büyük UML/sıra diyagramları yatay sayfaya alınır.
4. LibreOffice (UNO) içindekiler tablosunu sayfa numaralarıyla doldurur, docx ve pdf olarak kaydeder.
"""

# ruff: noqa: E501  (OOXML parçaları tek satırda okunur kalsın)
from __future__ import annotations

import hashlib
import re
import shutil
import socket
import struct
import subprocess
import sys
import tempfile
import time
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
OUT_DOCX = HERE / "rapor.docx"
OUT_PDF = HERE / "rapor.pdf"

FONT = "Calibri"
MONO = "Consolas"
# A4 (twip) ve kenar boşlukları: 2,2 cm
PAGE_W, PAGE_H, MARGIN = 11906, 16838, 1247
EMU_PER_TWIP = 635
TEXT_W = PAGE_W - 2 * MARGIN
# Yatay sayfaya alınan büyük diyagramlar (ekran görüntüleri dikey kalır)
LANDSCAPE = [
    "../diagrams/cd1-domain.png",
    "../diagrams/cd2-agent.png",
    "../diagrams/cd3-mission-state.png",
    "img/seq-kesinti.png",
    "img/seq-komut.png",
    "img/seq-senkron.png",
]


# --------------------------------------------------------------------------- 1. Markdown


def shift_headings(md: str, by: int) -> str:
    out, fenced = [], False
    for line in md.splitlines():
        if line.startswith("```"):
            fenced = not fenced
        if not fenced and re.match(r"^#{1,5} ", line):
            line = "#" * by + line
        out.append(line)
    return "\n".join(out)


SEPARATOR = re.compile(r"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$")


def split_row(line: str) -> list[str]:
    """Bir pipe tablo satırını hücrelere böler (ters tırnak içindeki | ve \\| bölmez)."""
    cells, cur, code, i = [], "", False, 0
    body = line.strip()
    body = body[1:] if body.startswith("|") else body
    body = body[:-1] if body.endswith("|") and not body.endswith("\\|") else body
    while i < len(body):
        ch = body[i]
        if ch == "\\" and i + 1 < len(body):
            cur += body[i : i + 2]
            i += 2
            continue
        if ch == "`":
            code = not code
        if ch == "|" and not code:
            cells.append(cur)
            cur = ""
        else:
            cur += ch
        i += 1
    cells.append(cur)
    return [c.strip() for c in cells]


def cell_width(cell: str) -> tuple[float, float]:
    """(toplam uzunluk, en uzun sözcük); kod biraz daha geniş sayılır."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", cell)
    text = text.replace("**", "").replace("\\|", "|")
    code_chars = sum(len(m) for m in re.findall(r"`([^`]*)`", text))
    text = text.replace("`", "")
    words = [len(w) * (1.15 if "`" in cell else 1.0) for w in text.split()] or [0.0]
    return len(text) + 0.15 * code_chars, max(words)


def size_tables(md: str) -> str:
    """pandoc sütunları eşit böler; ayırıcı satırdaki tire sayılarını içeriğe göre ayarlar."""
    lines = md.split("\n")
    out: list[str] = []
    i, fenced = 0, False
    while i < len(lines):
        line = lines[i]
        if line.startswith("```"):
            fenced = not fenced
        if (
            not fenced
            and line.lstrip().startswith("|")
            and i + 1 < len(lines)
            and SEPARATOR.match(lines[i + 1])
        ):
            j = i + 2
            while j < len(lines) and lines[j].lstrip().startswith("|"):
                j += 1
            header, sep, rows = (
                split_row(line),
                split_row(lines[i + 1]),
                [split_row(r) for r in lines[i + 2 : j]],
            )
            n = len(sep)
            # Her sütun en az en uzun sözcüğünü bölmeden taşır (9 pt'de ~0,18 cm/karakter + hücre payı);
            # kalan genişlik içeriğin uzunluğuna göre paylaştırılır.
            text_cm = TEXT_W / 567
            mins, contents = [], []
            for c in range(n):
                cells = [r[c] for r in [header, *rows] if c < len(r)]
                sizes = [cell_width(x) for x in cells] or [(0.0, 0.0)]
                mins.append(max(1.0, max(w for _, w in sizes) * 0.19 + 0.4))
                contents.append(max(1.0, min(max(t for t, _ in sizes), 48.0)))
            if sum(mins) >= text_cm:
                weights = mins
            else:
                rest = text_cm - sum(mins)
                weights = [m + rest * c / sum(contents) for m, c in zip(mins, contents, strict=True)]
            scale = 100 / sum(weights)
            new_sep = []
            for c, w in enumerate(weights):
                dashes = "-" * max(3, round(w * scale))
                left = ":" if sep[c].startswith(":") else ""
                right = ":" if sep[c].endswith(":") else ""
                new_sep.append(left + dashes + right)
            out.extend([line, "|" + "|".join(new_sep) + "|", *lines[i + 2 : j]])
            i = j
            continue
        out.append(line)
        i += 1
    return "\n".join(out)


def combined_markdown() -> str:
    chapters = sorted((HERE / "bolumler").glob("*.md"))
    parts = []
    for ch in chapters:
        if ch.name.startswith("90-"):
            parts.append(adr_appendix())
        parts.append(ch.read_text(encoding="utf-8"))
    text = "\n\n".join(parts)
    # Ek başlıkları numarasız
    text = re.sub(r"^(# Ek [A-Z] — .*)$", r"\1 {.unnumbered}", text, flags=re.M)
    return size_tables(text)


def adr_appendix() -> str:
    parts = [
        "# Ek A — Mimari karar kayıtları (tam metin)\n\n"
        "ADR'ler `docs/adr/` altındaki dosyaların aynısıdır. Her biri yazıldığı fazın tarihini taşır."
    ]
    for adr in sorted((ROOT / "docs" / "adr").glob("ADR-*.md")):
        md = adr.read_text(encoding="utf-8")
        md = re.sub(r"```mermaid.*?```", "*(Diyagram repodaki dosyada.)*", md, flags=re.S)
        # Göreli bağlantılar raporda çalışmaz: yalnız metni bırak
        md = re.sub(r"\[([^\]]+)\]\((?!https?:)[^)]+\)", r"\1", md)
        md = shift_headings(md, 1)
        md = re.sub(r"^(## .*)$", r"\1 {.unnumbered}", md, count=1, flags=re.M)
        md = re.sub(r"^(#{3,} .*)$", r"\1 {.unnumbered}", md, flags=re.M)
        parts.append(md)
    return "\n\n".join(parts)


# --------------------------------------------------------------------------- 2. reference.docx


FOOTER_XML = (
    '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
    '<w:ftr xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
    '<w:p><w:pPr><w:jc w:val="center"/></w:pPr>'
    '<w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:fldChar w:fldCharType="begin"/></w:r>'
    '<w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:instrText xml:space="preserve"> PAGE </w:instrText></w:r>'
    '<w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:fldChar w:fldCharType="separate"/></w:r>'
    '<w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:t>1</w:t></w:r>'
    '<w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:fldChar w:fldCharType="end"/></w:r>'
    "</w:p></w:ftr>"
)


def style_block(
    style_id: str, name: str, ppr: str = "", rpr: str = "", kind: str = "paragraph", extra: str = ""
) -> str:
    return (
        f'<w:style w:type="{kind}" w:customStyle="1" w:styleId="{style_id}"><w:name w:val="{name}"/>'
        f"{extra}<w:pPr>{ppr}</w:pPr><w:rPr>{rpr}</w:rPr></w:style>"
    )


def patch_styles(xml: str) -> str:
    fonts = f'<w:rFonts w:ascii="{FONT}" w:hAnsi="{FONT}" w:eastAsia="{FONT}" w:cs="{FONT}"/>'
    # Belge varsayılanı
    xml = re.sub(
        r"<w:rPrDefault>.*?</w:rPrDefault>",
        f'<w:rPrDefault><w:rPr>{fonts}<w:sz w:val="22"/><w:szCs w:val="22"/><w:lang w:val="tr-TR"/></w:rPr></w:rPrDefault>',
        xml,
        flags=re.S,
    )

    def replace_style(style_id: str, body: str) -> None:
        nonlocal xml
        pattern = rf'<w:style [^>]*w:styleId="{style_id}"[^>]*>.*?</w:style>'
        if re.search(pattern, xml, flags=re.S):
            xml = re.sub(pattern, body, xml, count=1, flags=re.S)
        else:
            xml = xml.replace("</w:styles>", body + "</w:styles>")

    spacing = '<w:spacing w:before="0" w:after="120" w:line="276" w:lineRule="auto"/>'
    for sid, name in [("BodyText", "Body Text"), ("FirstParagraph", "First Paragraph")]:
        replace_style(
            sid,
            style_block(
                sid,
                name,
                ppr=spacing + '<w:jc w:val="both"/>',
                extra='<w:basedOn w:val="Normal"/><w:qFormat/>',
            ),
        )
    # Compact: pandoc sıkı listelerde ve tablo hücrelerinde kullanır; hücreler son işlemde TableText olur
    replace_style(
        "Compact",
        style_block(
            "Compact",
            "Compact",
            ppr='<w:spacing w:before="20" w:after="40" w:line="264" w:lineRule="auto"/><w:jc w:val="left"/>',
            extra='<w:basedOn w:val="BodyText"/><w:qFormat/>',
        ),
    )
    replace_style(
        "TableText",
        style_block(
            "TableText",
            "Table Text",
            ppr='<w:spacing w:before="20" w:after="20" w:line="240" w:lineRule="auto"/><w:jc w:val="left"/>',
            rpr='<w:sz w:val="18"/><w:szCs w:val="18"/>',
            extra='<w:basedOn w:val="Normal"/><w:qFormat/>',
        ),
    )
    replace_style(
        "VerbatimChar",
        f'<w:style w:type="character" w:customStyle="1" w:styleId="VerbatimChar"><w:name w:val="Verbatim Char"/>'
        f'<w:rPr><w:rFonts w:ascii="{MONO}" w:hAnsi="{MONO}"/><w:sz w:val="20"/><w:szCs w:val="20"/></w:rPr></w:style>',
    )
    heading_color = "1F3864"
    sizes = {1: 32, 2: 26, 3: 23, 4: 22}
    for level, size in sizes.items():
        before, after = {1: (0, 240), 2: (280, 120), 3: (220, 80), 4: (180, 60)}[level]
        ppr = (
            f'<w:keepNext/><w:keepLines/><w:spacing w:before="{before}" w:after="{after}"/>'
            + ("<w:pageBreakBefore/>" if level == 1 else "")
            + f'<w:outlineLvl w:val="{level - 1}"/>'
        )
        rpr = f'{fonts}<w:b/><w:bCs/><w:color w:val="{heading_color}"/><w:sz w:val="{size}"/><w:szCs w:val="{size}"/>'
        replace_style(
            f"Heading{level}",
            f'<w:style w:type="paragraph" w:styleId="Heading{level}"><w:name w:val="heading {level}"/>'
            f'<w:basedOn w:val="Normal"/><w:next w:val="BodyText"/><w:uiPriority w:val="9"/><w:qFormat/>'
            f"<w:pPr>{ppr}</w:pPr><w:rPr>{rpr}</w:rPr></w:style>",
        )
    replace_style(
        "Title",
        style_block(
            "Title",
            "Title",
            ppr='<w:spacing w:before="3600" w:after="240"/><w:jc w:val="center"/>',
            rpr=f'{fonts}<w:b/><w:color w:val="{heading_color}"/><w:sz w:val="48"/><w:szCs w:val="48"/>',
            extra='<w:basedOn w:val="Normal"/><w:next w:val="BodyText"/><w:qFormat/>',
        ),
    )
    replace_style(
        "Subtitle",
        style_block(
            "Subtitle",
            "Subtitle",
            ppr='<w:spacing w:before="120" w:after="1200"/><w:jc w:val="center"/>',
            rpr='<w:color w:val="404040"/><w:sz w:val="28"/><w:szCs w:val="28"/>',
            extra='<w:basedOn w:val="Title"/><w:next w:val="BodyText"/><w:qFormat/>',
        ),
    )
    for sid, name in [("Author", "Author"), ("Date", "Date")]:
        replace_style(
            sid,
            style_block(
                sid,
                name,
                ppr='<w:spacing w:before="60" w:after="60"/><w:jc w:val="center"/>',
                rpr='<w:sz w:val="26"/><w:szCs w:val="26"/>',
                extra='<w:next w:val="BodyText"/><w:qFormat/>',
            ),
        )
    replace_style(
        "CaptionedFigure",
        style_block(
            "CaptionedFigure",
            "Captioned Figure",
            ppr='<w:keepNext/><w:spacing w:before="120" w:after="40"/><w:jc w:val="center"/>',
            extra='<w:basedOn w:val="Normal"/>',
        ),
    )
    replace_style(
        "ImageCaption",
        style_block(
            "ImageCaption",
            "Image Caption",
            ppr='<w:spacing w:before="40" w:after="200"/><w:jc w:val="center"/>',
            rpr='<w:i/><w:color w:val="404040"/><w:sz w:val="19"/><w:szCs w:val="19"/>',
            extra='<w:basedOn w:val="Normal"/>',
        ),
    )
    replace_style(
        "SourceCode",
        style_block(
            "SourceCode",
            "Source Code",
            ppr='<w:shd w:val="clear" w:color="auto" w:fill="F2F2F2"/><w:spacing w:before="60" w:after="120"/>',
            rpr=f'<w:rFonts w:ascii="{MONO}" w:hAnsi="{MONO}"/><w:sz w:val="18"/>',
            extra='<w:basedOn w:val="Normal"/><w:link w:val="VerbatimChar"/>',
        ),
    )
    border = '<w:{0} w:val="single" w:sz="4" w:space="0" w:color="A6A6A6"/>'
    borders = "".join(border.format(b) for b in ["top", "left", "bottom", "right", "insideH", "insideV"])
    replace_style(
        "Table",
        '<w:style w:type="table" w:default="1" w:styleId="Table"><w:name w:val="Table"/>'
        '<w:uiPriority w:val="99"/><w:qFormat/>'
        f'<w:tblPr><w:tblInd w:w="0" w:type="dxa"/><w:tblBorders>{borders}</w:tblBorders>'
        '<w:tblCellMar><w:top w:w="30" w:type="dxa"/><w:left w:w="80" w:type="dxa"/>'
        '<w:bottom w:w="30" w:type="dxa"/><w:right w:w="80" w:type="dxa"/></w:tblCellMar></w:tblPr>'
        '<w:tblStylePr w:type="firstRow"><w:rPr><w:b/><w:bCs/></w:rPr>'
        "<w:tblPr/><w:trPr><w:tblHeader/></w:trPr>"
        '<w:tcPr><w:shd w:val="clear" w:color="auto" w:fill="DCE3EE"/></w:tcPr></w:tblStylePr>'
        "</w:style>",
    )
    replace_style(
        "TOCHeading",
        style_block(
            "TOCHeading",
            "TOC Heading",
            ppr='<w:spacing w:before="0" w:after="240"/><w:pageBreakBefore/>',
            rpr=f'{fonts}<w:b/><w:color w:val="{heading_color}"/><w:sz w:val="32"/>',
            extra='<w:basedOn w:val="Normal"/><w:next w:val="BodyText"/><w:qFormat/>',
        ),
    )
    return xml


def section_props(landscape: bool, footer_rid: str | None) -> str:
    w, h = (PAGE_H, PAGE_W) if landscape else (PAGE_W, PAGE_H)
    orient = ' w:orient="landscape"' if landscape else ""
    footer = f'<w:footerReference w:type="default" r:id="{footer_rid}"/>' if footer_rid else ""
    return (
        f'<w:sectPr>{footer}<w:pgSz w:w="{w}" w:h="{h}"{orient}/>'
        f'<w:pgMar w:top="{MARGIN}" w:right="{MARGIN}" w:bottom="{MARGIN}" w:left="{MARGIN}" '
        f'w:header="567" w:footer="567" w:gutter="0"/></w:sectPr>'
    )


def build_reference(path: Path) -> None:
    raw = subprocess.run(
        ["pandoc", "--print-default-data-file", "reference.docx"], check=True, capture_output=True
    ).stdout
    src = path.with_suffix(".orig.docx")
    src.write_bytes(raw)
    with zipfile.ZipFile(src) as zin, zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename == "word/styles.xml":
                data = patch_styles(data.decode("utf-8")).encode("utf-8")
            elif item.filename == "word/document.xml":
                xml = data.decode("utf-8")
                xml = re.sub(
                    r"<w:sectPr\b[^>]*/>|<w:sectPr\b.*?</w:sectPr>",
                    section_props(False, "rIdFooter1"),
                    xml,
                    flags=re.S,
                )
                if 'xmlns:r="' not in xml:
                    xml = xml.replace(
                        "<w:document ",
                        '<w:document xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" ',
                        1,
                    )
                data = xml.encode("utf-8")
            elif item.filename == "word/_rels/document.xml.rels":
                data = (
                    data.decode("utf-8")
                    .replace(
                        "</Relationships>",
                        '<Relationship Id="rIdFooter1" '
                        'Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer" '
                        'Target="footer1.xml"/></Relationships>',
                    )
                    .encode("utf-8")
                )
            elif item.filename == "[Content_Types].xml":
                data = (
                    data.decode("utf-8")
                    .replace(
                        "</Types>",
                        '<Override PartName="/word/footer1.xml" '
                        'ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml"/></Types>',
                    )
                    .encode("utf-8")
                )
            zout.writestr(item, data)
        zout.writestr("word/footer1.xml", FOOTER_XML)
    src.unlink()


# --------------------------------------------------------------------------- 3. son işlemler


def png_size(data: bytes) -> tuple[int, int]:
    return struct.unpack(">II", data[16:24])


def fit_tables(xml: str) -> str:
    """pandoc sütun genişliklerini Letter yazı alanına göre yazar: A4 yazı alanına ölçekle."""

    def grid(m: re.Match[str]) -> str:
        cols = [int(w) for w in re.findall(r'<w:gridCol w:w="(\d+)"', m.group(0))]
        total = sum(cols) or 1
        scaled = [round(c * TEXT_W / total) for c in cols]
        return "<w:tblGrid>" + "".join(f'<w:gridCol w:w="{c}" />' for c in scaled) + "</w:tblGrid>"

    xml = re.sub(r"<w:tblGrid>.*?</w:tblGrid>", grid, xml, flags=re.S)
    return xml.replace('<w:tblW w:type="pct" w:w="5000" />', f'<w:tblW w:type="dxa" w:w="{TEXT_W}" />')


def paragraphs(fragment: str) -> list[str]:
    return re.findall(r"<w:p[ >](?:(?!<w:p[ >]).)*?</w:p>", fragment, flags=re.S)


def plain(fragment: str) -> str:
    return re.sub(r"<[^>]+>", "", fragment)


def is_short_lead_in(gap: str) -> bool:
    """Boş ya da yalnız başlık + en çok 2 kısa paragraf (tablo, resim yok)."""
    if "<w:tbl" in gap or "<w:drawing" in gap:
        return False
    paras = paragraphs(gap)
    return len(paras) <= 3 and len(plain(gap)) <= 700


def lead_in_height(gap: str) -> int:
    """Yatay sayfada girişin kaba yüksekliği (twip)."""
    height = 0
    for para in paragraphs(gap):
        if 'w:val="Heading' in para:
            height += 750
        else:
            lines = -(-len(plain(para)) // 150) or 1
            height += lines * 290 + 140
    return height


def style_tables(xml: str) -> str:
    """Tablo hücrelerinde küçük yazı (TableText) ve hücreye uygun kod boyutu."""

    def one(m: re.Match[str]) -> str:
        tbl = m.group(0).replace('<w:pStyle w:val="Compact" />', '<w:pStyle w:val="TableText" />')
        tbl = tbl.replace('<w:pStyle w:val="Compact"/>', '<w:pStyle w:val="TableText"/>')
        return re.sub(
            r'(<w:rStyle w:val="VerbatimChar" ?/>)',
            r'\1<w:sz w:val="16" /><w:szCs w:val="16" />',
            tbl,
        )

    return re.sub(r"<w:tbl>.*?</w:tbl>", one, xml, flags=re.S)


def post_process(docx: Path) -> int:
    """A4 son bölüm + sayfa numarası, tam genişlikte tablolar, büyük diyagramlar yatay sayfada."""
    wanted = {hashlib.sha256((HERE / p).read_bytes()).hexdigest() for p in LANDSCAPE}
    tmp = docx.with_suffix(".tmp.docx")
    with zipfile.ZipFile(docx) as zin:
        xml = zin.read("word/document.xml").decode("utf-8")
        rels = zin.read("word/_rels/document.xml.rels").decode("utf-8")
        rid_target = {}
        for rel in re.findall(r"<Relationship [^>]*>", rels):
            rid = re.search(r'Id="([^"]+)"', rel)
            target = re.search(r'Target="([^"]+)"', rel)
            if rid and target:
                rid_target[rid.group(1)] = target.group(1)
        footer_rid = next((r for r, t in rid_target.items() if t == "footer1.xml"), None)

        # Son bölüm: pandoc boş <w:sectPr /> bırakır (LibreOffice bunu Letter sayar)
        xml = re.sub(
            r"(?:<w:sectPr\b[^>]*/>|<w:sectPr\b(?:(?!<w:sectPr).)*?</w:sectPr>)(?=</w:body>)",
            section_props(False, footer_rid),
            xml,
            flags=re.S,
        )
        xml = style_tables(fit_tables(xml))

        max_w = (PAGE_H - 2 * MARGIN) * EMU_PER_TWIP
        max_h = int((PAGE_W - 2 * MARGIN - 900) * EMU_PER_TWIP)  # başlık satırı için pay
        count = 0
        out: list[str] = []
        pos = prev_end = 0
        for m in re.finditer(r"<w:p>(?:(?!<w:p>).)*?<w:drawing>.*?</w:p>", xml, flags=re.S):
            para = m.group(0)
            rid = re.search(r'r:embed="([^"]+)"', para)
            if not rid:
                continue
            target = rid_target.get(rid.group(1), "")
            data = zin.read("word/" + target) if target else b""
            if hashlib.sha256(data).hexdigest() not in wanted:
                continue
            gap = xml[pos : m.start()]
            # Önceki yatay sayfadan hemen sonra gelen kısa giriş (başlık + bir iki cümle) ayrı bir dikey
            # sayfada yalnız kalmasın: diyagramla aynı yatay sayfaya alınır, diyagram o kadar küçülür.
            lead_in = count > 0 and pos == prev_end and is_short_lead_in(gap)
            w_px, h_px = png_size(data)
            room = max_h - (lead_in_height(gap) * EMU_PER_TWIP if lead_in else 0)
            scale = min(max_w / w_px, room / h_px)
            cx, cy = int(w_px * scale), int(h_px * scale)
            para = re.sub(r'(<wp:extent )cx="\d+" cy="\d+"', rf'\1cx="{cx}" cy="{cy}"', para)
            para = re.sub(r'(<a:ext )cx="\d+" cy="\d+"', rf'\1cx="{cx}" cy="{cy}"', para)
            # başlık paragrafı (Image Caption) varsa onu da yatay bölüme al
            rest = xml[m.end() :]
            cap = re.match(r"\s*<w:p>(?:(?!</w:p>).)*?ImageCaption.*?</w:p>", rest, flags=re.S)
            end = m.end() + (cap.end() if cap else 0)
            caption = cap.group(0) if cap else ""
            out.append(gap)
            if not lead_in:
                # dikey bölümü kapat (art arda iki yatay diyagram arasında boş dikey sayfa açma)
                out.append(f"<w:p><w:pPr>{section_props(False, footer_rid)}</w:pPr></w:p>")
            out.append(para + caption)
            out.append(f"<w:p><w:pPr>{section_props(True, footer_rid)}</w:pPr></w:p>")
            pos = prev_end = end
            count += 1
        out.append(xml[pos:])
        # kapakta sayfa numarası yok: ilk bölümün ilk sayfası "ilk sayfa" altbilgisini (boş) kullanır
        new_xml = re.sub(
            r"(<w:sectPr>.*?)(</w:sectPr>)", r"\1<w:titlePg/>\2", "".join(out), count=1, flags=re.S
        )
        with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as zout:
            for item in zin.infolist():
                data = (
                    new_xml.encode("utf-8")
                    if item.filename == "word/document.xml"
                    else zin.read(item.filename)
                )
                zout.writestr(item, data)
    tmp.replace(docx)
    return count


# --------------------------------------------------------------------------- 4. LibreOffice


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def finalize_with_libreoffice(src: Path) -> None:
    import uno  # LibreOffice'in Python köprüsü
    from com.sun.star.beans import PropertyValue

    def props(**kw: object) -> tuple:
        out = []
        for k, v in kw.items():
            p = PropertyValue()
            p.Name, p.Value = k, v
            out.append(p)
        return tuple(out)

    port = free_port()
    profile = Path(tempfile.mkdtemp(prefix="lo-profile-"))
    proc = subprocess.Popen(
        [
            "soffice",
            "--headless",
            "--invisible",
            "--nologo",
            "--norestore",
            f"-env:UserInstallation=file://{profile}",
            f"--accept=socket,host=127.0.0.1,port={port};urp;",
        ],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    try:
        local = uno.getComponentContext()
        resolver = local.ServiceManager.createInstanceWithContext("com.sun.star.bridge.UnoUrlResolver", local)
        ctx = None
        for _ in range(60):
            try:
                ctx = resolver.resolve(
                    f"uno:socket,host=127.0.0.1,port={port};urp;StarOffice.ComponentContext"
                )
                break
            except Exception:
                time.sleep(0.5)
        if ctx is None:
            raise RuntimeError("LibreOffice'e bağlanılamadı")
        desktop = ctx.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", ctx)
        doc = desktop.loadComponentFromURL(src.resolve().as_uri(), "_blank", 0, props(Hidden=True))
        indexes = doc.getDocumentIndexes()
        for _ in range(2):  # ikinci tur: içindekilerin kendi sayfa kaymasını yansıt
            for i in range(indexes.getCount()):
                indexes.getByIndex(i).update()
            doc.refresh()
        doc.storeToURL(OUT_DOCX.resolve().as_uri(), props(FilterName="MS Word 2007 XML"))
        doc.storeToURL(OUT_PDF.resolve().as_uri(), props(FilterName="writer_pdf_Export"))
        pages = doc.getCurrentController().getPropertyValue("PageCount")
        doc.close(True)
        print(f"sayfa: {pages}")
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=20)
        except subprocess.TimeoutExpired:
            proc.kill()
        shutil.rmtree(profile, ignore_errors=True)


def main() -> int:
    with tempfile.TemporaryDirectory() as tmpdir:
        tmp = Path(tmpdir)
        md = tmp / "rapor.md"
        md.write_text(combined_markdown(), encoding="utf-8")
        ref = tmp / "reference.docx"
        build_reference(ref)
        raw = tmp / "rapor-pandoc.docx"
        subprocess.run(
            [
                "pandoc",
                str(md),
                "-o",
                str(raw),
                "--from=markdown+implicit_figures",
                f"--reference-doc={ref}",
                f"--resource-path={HERE}",
                "--toc",
                "--toc-depth=2",
                "--number-sections",
                # her pipe tablo "geniş" sayılsın: sütun oranları ayırıcıdaki tire sayılarından gelir
                "--columns=20",
            ],
            check=True,
        )
        n = post_process(raw)
        print(f"yatay sayfaya alınan diyagram: {n}")
        finalize_with_libreoffice(raw)
    print(f"→ {OUT_DOCX.relative_to(ROOT)}, {OUT_PDF.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
