from __future__ import annotations

from pathlib import Path
from typing import Callable
import xml.etree.ElementTree as ElementTree


def export_document(
    export_format: str,
    source_path: Path,
    output_path: Path,
    pages: list[dict],
    overwrite: bool,
    *,
    progress: Callable[[str, int, int], None],
) -> dict:
    if not source_path.exists():
        raise ValueError(f"Source file does not exist: {source_path}")
    if output_path.exists() and not overwrite:
        raise FileExistsError(f"The output file already exists: {output_path}")
    if output_path.resolve() == source_path.resolve():
        raise ValueError("An export cannot replace the source file.")
    output_path.parent.mkdir(parents=True, exist_ok=True)

    normalized = export_format.lower().lstrip(".")
    progress(f"Exporting {normalized.upper()}", 1, 1)
    if normalized == "txt":
        _export_txt(output_path, pages)
    elif normalized == "docx":
        _export_docx(output_path, pages)
    elif normalized == "pdf":
        _export_searchable_pdf(source_path, output_path, pages)
    elif normalized in {"layered-pdf", "layered_pdf", "layered"}:
        _export_layered_pdf(source_path, output_path, pages)
    else:
        raise ValueError(f"Unsupported export format: {export_format!r}.")
    return {"output_path": str(output_path)}


def _combined_pages(pages: list[dict]) -> list[dict]:
    return sorted(pages, key=lambda page: int(page["page_number"]))


def _export_txt(output_path: Path, pages: list[dict]) -> None:
    ordered = _combined_pages(pages)
    include_headings = len(ordered) > 1
    sections: list[str] = []
    for page in ordered:
        text = str(page.get("text", "")).rstrip()
        if include_headings:
            sections.append(f"--- Page {page['page_number']} ---\n\n{text}")
        else:
            sections.append(text)
    output_path.write_text("\n\n".join(sections) + "\n", encoding="utf-8")


def _export_docx(output_path: Path, pages: list[dict]) -> None:
    try:
        from docx import Document
    except ImportError as exc:
        raise RuntimeError("python-docx is required for DOCX export.") from exc

    document = Document()
    ordered = _combined_pages(pages)
    for index, page in enumerate(ordered):
        if len(ordered) > 1:
            document.add_heading(f"Page {page['page_number']}", level=1)
        blocks = _formatted_blocks(page)
        if blocks:
            for block in blocks:
                if block["type"] == "table":
                    _add_docx_table(document, block["rows"])
                else:
                    paragraph = document.add_paragraph(style=block.get("style"))
                    for run in block["runs"]:
                        part = paragraph.add_run(run["text"])
                        part.bold = run["bold"]
                        part.italic = run["italic"]
        else:
            text = str(page.get("text", ""))
            for line in text.split("\n"):
                paragraph = document.add_paragraph()
                paragraph.add_run(line)
        if index + 1 < len(ordered):
            document.add_page_break()
    document.save(output_path)


def _export_searchable_pdf(
    source_path: Path,
    output_path: Path,
    pages: list[dict],
) -> None:
    try:
        import fitz
        from PIL import Image
    except ImportError as exc:
        raise RuntimeError("PyMuPDF and Pillow are required for PDF export.") from exc

    if source_path.suffix.lower() == ".pdf":
        output = fitz.open(source_path)
        if output.needs_pass:
            raise ValueError("The source PDF is password-protected.")
    else:
        output = fitz.open()
        with Image.open(source_path) as image:
            width, height = image.size
            page = output.new_page(width=width, height=height)
            page.insert_image(page.rect, filename=str(source_path))

    try:
        ordered = _combined_pages(pages)
        if output.page_count != len(ordered):
            raise ValueError(
                "The OCR page count no longer matches the source page count."
            )
        for page_data in ordered:
            page = output[int(page_data["page_number"]) - 1]
            text = str(page_data.get("text", ""))
            if not text.strip():
                continue
            margin = min(36.0, page.rect.width / 20, page.rect.height / 20)
            rect = fitz.Rect(
                margin,
                margin,
                max(margin + 1, page.rect.width - margin),
                max(margin + 1, page.rect.height - margin),
            )
            font_size = 9.0
            remaining = -1
            while font_size >= 3:
                remaining = page.insert_textbox(
                    rect,
                    text,
                    fontsize=font_size,
                    fontname="helv",
                    overlay=True,
                    render_mode=3,
                )
                if remaining >= 0:
                    break
                font_size -= 1
            if remaining < 0:
                raise RuntimeError(
                    f"The searchable text for page {page_data['page_number']} did not fit."
                )
        output.save(output_path, garbage=4, deflate=True)
    finally:
        output.close()


def _export_layered_pdf(
    source_path: Path,
    output_path: Path,
    pages: list[dict],
) -> None:
    try:
        import fitz
        from PIL import Image
    except ImportError as exc:
        raise RuntimeError("PyMuPDF and Pillow are required for layered PDF export.") from exc

    document = fitz.open()
    original_layer = document.add_ocg(
        "Original Source",
        config=-1,
        on=True,
        intent="View",
        usage="View",
    )
    transcription_layer = document.add_ocg(
        "Editable Transcription",
        config=-1,
        on=False,
        intent="View",
        usage="View",
    )
    try:
        ordered_pages = _combined_pages(pages)
        page_sizes = _source_page_sizes(source_path, ordered_pages)
        for page_data, (page_width, page_height) in zip(
            ordered_pages, page_sizes, strict=True
        ):
            preview_path = Path(page_data.get("preview_path", ""))
            if not preview_path.is_file():
                raise FileNotFoundError(
                    f"The source preview for page {page_data['page_number']} is missing."
                )
            page = document.new_page(
                width=page_width,
                height=page_height,
            )
            page.insert_image(
                page.rect,
                filename=str(preview_path),
                oc=original_layer,
                overlay=True,
                keep_proportion=True,
            )
            margin = min(36.0, page.rect.width / 20, page.rect.height / 20)
            transcription_rect = fitz.Rect(
                margin,
                margin,
                max(margin + 1, page.rect.width - margin),
                max(margin + 1, page.rect.height - margin),
            )
            page.draw_rect(
                page.rect,
                fill=(0.98, 0.98, 0.98),
                fill_opacity=0.94,
                color=None,
                oc=transcription_layer,
                overlay=True,
            )
            heading_rect = fitz.Rect(
                transcription_rect.x0,
                transcription_rect.y0,
                transcription_rect.x1,
                transcription_rect.y0 + 24,
            )
            page.insert_textbox(
                heading_rect,
                f"Transcription — Page {page_data['page_number']}",
                fontsize=12,
                fontname="helv",
                color=(0.15, 0.15, 0.15),
                oc=transcription_layer,
                overlay=True,
            )
            text_rect = fitz.Rect(
                transcription_rect.x0,
                heading_rect.y1 + 8,
                transcription_rect.x1,
                transcription_rect.y1,
            )
            blocks = _formatted_blocks(page_data)
            if not blocks:
                blocks = [
                    {
                        "type": "paragraph",
                        "style": None,
                        "runs": [{"text": str(page_data.get("text", "")), "bold": False, "italic": False}],
                    }
                ]
            _draw_layered_blocks(
                page,
                text_rect,
                blocks,
                transcription_layer,
            )
            if not str(page_data.get("text", "")).strip():
                page.insert_textbox(
                    text_rect,
                    "No transcription available.",
                    fontsize=11,
                    fontname="helv",
                    color=(0.4, 0.4, 0.4),
                    oc=transcription_layer,
                    overlay=True,
                )

        document.save(output_path, garbage=4, deflate=True)
    finally:
        document.close()


def _source_page_sizes(
    source_path: Path,
    pages: list[dict],
) -> list[tuple[float, float]]:
    if source_path.suffix.lower() == ".pdf":
        import fitz

        with fitz.open(source_path) as source:
            if source.needs_pass:
                raise ValueError("The source PDF is password-protected.")
            if source.page_count != len(pages):
                raise ValueError(
                    "The OCR page count no longer matches the source page count."
                )
            return [(page.rect.width, page.rect.height) for page in source]

    from PIL import Image, ImageOps

    with Image.open(source_path) as image:
        image.seek(0)
        prepared = ImageOps.exif_transpose(image)
        dpi = image.info.get("dpi", (96.0, 96.0))
        dpi_x = float(dpi[0]) if dpi and dpi[0] else 96.0
        dpi_y = float(dpi[1]) if dpi and len(dpi) > 1 and dpi[1] else dpi_x
        return [(prepared.width * 72.0 / dpi_x, prepared.height * 72.0 / dpi_y)]


def _formatted_blocks(page: dict) -> list[dict]:
    xaml = page.get("formatted_xaml")
    if not isinstance(xaml, str) or not xaml.strip():
        return []
    try:
        root = ElementTree.fromstring(xaml)
    except ElementTree.ParseError:
        return []

    blocks: list[dict] = []
    for child in list(root):
        name = _xml_name(child)
        if name == "Paragraph":
            block = _paragraph_block(child)
            if block:
                blocks.append(block)
        elif name == "List":
            marker = child.attrib.get("MarkerStyle", "Disc")
            for index, item in enumerate(
                (node for node in list(child) if _xml_name(node) == "ListItem"),
                start=1,
            ):
                for paragraph in child_paragraphs(item):
                    block = _paragraph_block(paragraph)
                    if not block:
                        continue
                    prefix = "• " if marker == "Disc" else f"{index}. "
                    block["runs"].insert(
                        0, {"text": prefix, "bold": False, "italic": False}
                    )
                    blocks.append(block)
        elif name == "Table":
            rows = _table_rows(child)
            if rows:
                blocks.append({"type": "table", "rows": rows})
    return blocks


def child_paragraphs(element: ElementTree.Element) -> list[ElementTree.Element]:
    return [
        descendant
        for descendant in element.iter()
        if _xml_name(descendant) == "Paragraph"
    ]


def _table_rows(table: ElementTree.Element) -> list[list[str]]:
    rows: list[list[str]] = []
    for row in table.iter():
        if _xml_name(row) != "TableRow":
            continue
        cells: list[str] = []
        for cell in list(row):
            if _xml_name(cell) != "TableCell":
                continue
            cells.append(
                "\n".join(
                    _plain_runs(paragraph)
                    for paragraph in child_paragraphs(cell)
                ).strip()
            )
        if cells:
            rows.append(cells)
    return rows


def _paragraph_block(paragraph: ElementTree.Element) -> dict | None:
    runs = _runs(paragraph)
    if not runs:
        return None
    return {
        "type": "paragraph",
        "style": None,
        "runs": runs,
    }


def _runs(element: ElementTree.Element) -> list[dict]:
    runs: list[dict] = []
    if element.text:
        runs.append(
            {"text": element.text, "bold": False, "italic": False}
        )
    for child in list(element):
        text = "".join(child.itertext())
        if text:
            runs.append(
                {
                    "text": text,
                    "bold": child.attrib.get("FontWeight") in {"Bold", "SemiBold"},
                    "italic": child.attrib.get("FontStyle") == "Italic",
                }
            )
        if child.tail:
            runs.append(
                {"text": child.tail, "bold": False, "italic": False}
            )
    return runs


def _plain_runs(element: ElementTree.Element) -> str:
    return "".join(run["text"] for run in _runs(element))


def _xml_name(element: ElementTree.Element) -> str:
    return element.tag.rsplit("}", 1)[-1]


def _add_docx_table(document, rows: list[list[str]]) -> None:
    from docx.enum.style import WD_STYLE_TYPE

    table = document.add_table(
        rows=len(rows),
        cols=max((len(row) for row in rows), default=1),
    )
    if "Table Grid" in [
        style.name
        for style in document.styles
        if style.type == WD_STYLE_TYPE.TABLE
    ]:
        table.style = "Table Grid"
    for row_index, values in enumerate(rows):
        for column_index, value in enumerate(values):
            table.cell(row_index, column_index).text = value


def _draw_layered_blocks(
    page,
    rect,
    blocks: list[dict],
    optional_content: int,
) -> None:
    import fitz

    cursor_y = rect.y0
    for block in blocks:
        if cursor_y >= rect.y1:
            raise RuntimeError("The formatted transcription did not fit on the page.")
        if block["type"] == "table":
            rows = block["rows"]
            columns = max((len(row) for row in rows), default=1)
            row_height = 22.0
            table_height = row_height * len(rows)
            if cursor_y + table_height > rect.y1:
                raise RuntimeError("The formatted table did not fit on the page.")
            column_width = rect.width / columns
            table_rect = fitz.Rect(
                rect.x0,
                cursor_y,
                rect.x1,
                cursor_y + table_height,
            )
            page.draw_rect(
                table_rect,
                color=(0.45, 0.45, 0.45),
                width=0.5,
                oc=optional_content,
                overlay=True,
            )
            for column in range(1, columns):
                x = rect.x0 + column * column_width
                page.draw_line(
                    fitz.Point(x, table_rect.y0),
                    fitz.Point(x, table_rect.y1),
                    color=(0.45, 0.45, 0.45),
                    width=0.5,
                    oc=optional_content,
                    overlay=True,
                )
            for row_index, values in enumerate(rows):
                y0 = cursor_y + row_index * row_height
                if row_index:
                    page.draw_line(
                        fitz.Point(rect.x0, y0),
                        fitz.Point(rect.x1, y0),
                        color=(0.45, 0.45, 0.45),
                        width=0.5,
                        oc=optional_content,
                        overlay=True,
                    )
                for column_index, value in enumerate(values):
                    cell = fitz.Rect(
                        rect.x0 + column_index * column_width + 4,
                        y0 + 3,
                        rect.x0 + (column_index + 1) * column_width - 4,
                        y0 + row_height - 3,
                    )
                    page.insert_textbox(
                        cell,
                        value,
                        fontsize=8,
                        fontname="helv",
                        oc=optional_content,
                        overlay=True,
                    )
            cursor_y += table_height + 8
            continue

        text = "".join(run["text"] for run in block["runs"])
        block_height = max(18.0, 11.0 * (text.count("\n") + 1) * 1.25)
        text_rect = fitz.Rect(rect.x0, cursor_y, rect.x1, min(rect.y1, cursor_y + block_height))
        remaining = page.insert_textbox(
            text_rect,
            text,
            fontsize=11,
            fontname="helv",
            color=(0.1, 0.1, 0.1),
            lineheight=1.25,
            oc=optional_content,
            overlay=True,
        )
        if remaining < 0:
            larger = fitz.Rect(rect.x0, cursor_y, rect.x1, rect.y1)
            remaining = page.insert_textbox(
                larger,
                text,
                fontsize=9,
                fontname="helv",
                color=(0.1, 0.1, 0.1),
                lineheight=1.2,
                oc=optional_content,
                overlay=True,
            )
            if remaining < 0:
                raise RuntimeError("The formatted transcription did not fit on the page.")
            cursor_y = rect.y1
        else:
            cursor_y += block_height + 4
