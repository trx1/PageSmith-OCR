from __future__ import annotations

import shutil
from pathlib import Path
from typing import Callable

SUPPORTED_EXTENSIONS = {
    ".pdf",
    ".jpg",
    ".jpeg",
    ".png",
    ".tif",
    ".tiff",
    ".bmp",
    ".webp",
}


def inspect_document(
    file_path: Path,
    preview_directory: Path,
    *,
    dpi: int,
    progress: Callable[[str, int, int], None],
) -> dict:
    if not file_path.exists():
        raise ValueError(f"Input file does not exist: {file_path}")
    if not file_path.is_file():
        raise ValueError(f"Input path is not a file: {file_path}")
    if file_path.suffix.lower() not in SUPPORTED_EXTENSIONS:
        raise ValueError(f"Unsupported input format: {file_path.suffix or '(none)'}")
    if dpi < 72 or dpi > 600:
        raise ValueError("Render DPI must be between 72 and 600.")

    preview_directory.mkdir(parents=True, exist_ok=True)
    if file_path.suffix.lower() == ".pdf":
        pages = _render_pdf(file_path, preview_directory, dpi, progress)
    else:
        pages = _render_image(file_path, preview_directory, progress)
    return {"file_path": str(file_path), "pages": pages}


def _render_pdf(
    file_path: Path,
    preview_directory: Path,
    dpi: int,
    progress: Callable[[str, int, int], None],
) -> list[dict]:
    try:
        import fitz
    except ImportError as exc:
        raise RuntimeError("PyMuPDF is required to open PDF files.") from exc

    with fitz.open(file_path) as document:
        if document.needs_pass:
            raise ValueError(
                "The PDF is password-protected. Unlock it before opening it in PageSmith."
            )
        if document.page_count == 0:
            raise ValueError("The PDF has no pages.")

        pages: list[dict] = []
        zoom = dpi / 72.0
        matrix = fitz.Matrix(zoom, zoom)
        for index, page in enumerate(document, start=1):
            progress("Rendering PDF page", index, document.page_count)
            preview_path = preview_directory / f"page-{index:04d}.png"
            pixmap = page.get_pixmap(matrix=matrix, alpha=False)
            pixmap.save(preview_path)
            pages.append(
                _page_record(index, preview_path, pixmap.width, pixmap.height)
            )
        return pages


def _render_image(
    file_path: Path,
    preview_directory: Path,
    progress: Callable[[str, int, int], None],
) -> list[dict]:
    try:
        from PIL import Image, ImageOps
    except ImportError as exc:
        raise RuntimeError("Pillow is required to open image files.") from exc

    progress("Preparing image", 1, 1)
    with Image.open(file_path) as image:
        image.seek(0)
        prepared = ImageOps.exif_transpose(image)
        if prepared.mode in ("RGBA", "LA") or "transparency" in prepared.info:
            alpha = prepared.convert("RGBA")
            background = Image.new("RGBA", alpha.size, "white")
            background.alpha_composite(alpha)
            prepared = background.convert("RGB")
        else:
            prepared = prepared.convert("RGB")
        preview_path = preview_directory / "page-0001.png"
        prepared.save(preview_path, format="PNG")
        return [
            _page_record(1, preview_path, prepared.width, prepared.height)
        ]


def apply_page_transform(
    source_path: Path,
    destination_path: Path,
    rotation: int,
    crop: list[float] | None,
) -> Path:
    try:
        from PIL import Image, ImageOps
    except ImportError as exc:
        raise RuntimeError("Pillow is required to rotate or crop pages.") from exc

    destination_path.parent.mkdir(parents=True, exist_ok=True)
    with Image.open(source_path) as image:
        transformed = ImageOps.exif_transpose(image).convert("RGB")
        if crop:
            if len(crop) != 4:
                raise ValueError("Crop must contain left, top, width, and height.")
            left, top, width, height = crop
            right, bottom = left + width, top + height
            if (
                left < 0
                or top < 0
                or width <= 0
                or height <= 0
                or right > transformed.width
                or bottom > transformed.height
            ):
                raise ValueError("Crop values are outside the page bounds.")
            transformed = transformed.crop((int(left), int(top), int(right), int(bottom)))
        normalized_rotation = rotation % 360
        if normalized_rotation not in (0, 90, 180, 270):
            raise ValueError("Rotation must be 0, 90, 180, or 270 degrees.")
        if normalized_rotation:
            transformed = transformed.rotate(-normalized_rotation, expand=True)
        transformed.save(destination_path, format="PNG")
        return destination_path


def copy_source(source_path: Path, destination_path: Path) -> Path:
    destination_path.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source_path, destination_path)
    return destination_path


def _page_record(number: int, path: Path, width: int, height: int) -> dict:
    return {
        "page_number": number,
        "text": "",
        "preview_path": str(path),
        "width": width,
        "height": height,
        "rotation": 0,
        "crop": None,
        "status": "Pending",
        "words": [],
    }
