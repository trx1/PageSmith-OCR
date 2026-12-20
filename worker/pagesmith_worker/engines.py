from __future__ import annotations

import hashlib
import importlib.util
import os
import platform
import subprocess
import sys
import time
import urllib.request
import xml.etree.ElementTree as ElementTree
from pathlib import Path
from typing import Callable

from .document import apply_page_transform

MODEL_CACHE = (
    Path(os.environ.get("PAGESMITH_MODEL_CACHE", Path.home() / ".pagesmith" / "models"))
)
KRAKEN_MODEL_NAME = "medium.safetensors"
KRAKEN_MODEL_URL = (
    "https://zenodo.org/api/records/21788410/files/medium.safetensors/content"
)
KRAKEN_MODEL_SHA256 = os.environ.get("PAGESMITH_KRAKEN_MODEL_SHA256")
KRAKEN_MODEL_MD5 = "e3411a453ce3b9e9efae3f8631d85762"


class EngineError(RuntimeError):
    pass


def engine_health() -> list[dict]:
    kraken_model = _kraken_model_path()
    engines = [
        {
            "id": "stub",
            "name": "Controlled test stub",
            "available": True,
            "message": "Deterministic workflow-only recognition; not for production accuracy.",
            "requires_download": False,
        },
        _health(
            "kraken",
            "Kraken 7.3",
            importlib.util.find_spec("kraken") is not None and kraken_model.exists(),
            (
                "Ready."
                if importlib.util.find_spec("kraken") is not None and kraken_model.exists()
                else "Install the optional Kraken runtime and download medium.safetensors."
            ),
            importlib.util.find_spec("kraken") is None or not kraken_model.exists(),
        ),
        _health(
            "paddle",
            "PaddleOCR",
            importlib.util.find_spec("paddleocr") is not None,
            (
                "Ready."
                if importlib.util.find_spec("paddleocr") is not None
                else "Install the optional PaddleOCR runtime."
            ),
            True,
        ),
        _health(
            "windows",
            "Windows OCR",
            platform.system() == "Windows" and _windows_ocr_engine_ready(),
            (
                "Ready."
                if platform.system() == "Windows" and _windows_ocr_engine_ready()
                else "Install winsdk and an English OCR language pack on Windows."
            ),
            True,
        ),
    ]
    return engines


def _health(engine_id: str, name: str, available: bool, message: str, download: bool) -> dict:
    return {
        "id": engine_id,
        "name": name,
        "available": available,
        "message": message,
        "requires_download": download,
    }


def _windows_ocr_engine_ready() -> bool:
    if platform.system() != "Windows":
        return False
    try:
        from winsdk.windows.media.ocr import OcrEngine

        return OcrEngine.try_create_from_user_profile_languages() is not None
    except ImportError:
        return False


def recognize_document(
    file_path: Path,
    preview_directory: Path,
    pages: list[dict],
    options: dict,
    *,
    progress: Callable[[str, int, int], None],
) -> dict:
    started = time.perf_counter()
    requested_engine = str(options.get("engine") or "auto").lower()
    profile = str(options.get("profile") or "automatic").lower()
    health = {engine["id"]: engine for engine in engine_health()}
    engine = _select_engine(requested_engine, profile, health)
    recognizer = _create_engine(engine, bool(options.get("use_gpu", True)))

    output_pages: list[dict] = []
    work_directory = preview_directory / "ocr"
    work_directory.mkdir(parents=True, exist_ok=True)
    for index, page in enumerate(pages, start=1):
        progress(f"Recognizing page {page['page_number']} with {engine}", index, len(pages))
        preview_path = Path(page["preview_path"])
        if not preview_path.exists():
            raise EngineError(f"Preview is missing for page {page['page_number']}.")
        ocr_path = work_directory / f"page-{page['page_number']:04d}.png"
        apply_page_transform(
            preview_path,
            ocr_path,
            int(page.get("rotation") or 0),
            page.get("crop"),
        )
        recognized = recognizer.recognize(ocr_path)
        text = str(recognized.get("text", ""))
        if bool(options.get("reflow_line_wraps", True)):
            paragraphs = recognized.get("paragraphs")
            text = (
                reflow_paragraphs(paragraphs)
                if isinstance(paragraphs, list) and paragraphs
                else reflow_line_wraps(text)
            )
        output_pages.append(
            {
                **page,
                "text": text,
                "formatted_xaml": None,
                "status": "Ready",
                "words": recognized.get("words", []),
            }
        )

    elapsed = round((time.perf_counter() - started) * 1000)
    return {
        "file_path": str(file_path),
        "engine": engine,
        "profile": profile,
        "hardware": recognizer.hardware,
        "elapsed_ms": elapsed,
        "pages": output_pages,
    }


def reflow_line_wraps(text: str) -> str:
    lines = text.replace("\r\n", "\n").replace("\r", "\n").split("\n")
    paragraphs: list[str] = []
    current: list[str] = []
    for raw_line in lines:
        line = raw_line.strip()
        if not line:
            if current:
                paragraphs.append(_join_wrapped_lines(current))
                current = []
            continue
        current.append(line)
    if current:
        paragraphs.append(_join_wrapped_lines(current))

    return "\n\n".join(paragraphs) + ("\n" if paragraphs else "")


def reflow_paragraphs(paragraphs: list[list[str]]) -> str:
    combined = [
        _join_wrapped_lines([line.strip() for line in paragraph if line.strip()])
        for paragraph in paragraphs
    ]
    combined = [paragraph for paragraph in combined if paragraph]
    return "\n\n".join(combined) + ("\n" if combined else "")


def _join_wrapped_lines(lines: list[str]) -> str:
    output = ""
    for line in lines:
        if output.endswith("-") and line and line[0].isalnum():
            output = output[:-1] + line
        elif output:
            output += " " + line
        else:
            output = line
    return output


def ensure_kraken_model(
    progress: Callable[[str, int, int], None],
) -> Path:
    destination = _kraken_model_path()
    if destination.exists():
        if not _model_checksum_matches(destination):
            raise EngineError(
                "The cached Kraken model is corrupt. Remove it from the model cache and retry."
            )
        return destination

    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_suffix(destination.suffix + ".download")
    progress("Downloading Kraken recognition model", 0, 0)
    try:
        urllib.request.urlretrieve(KRAKEN_MODEL_URL, temporary)
        if not _model_checksum_matches(temporary):
            raise EngineError("The Kraken model download did not match its checksum.")
        temporary.replace(destination)
    except Exception:
        temporary.unlink(missing_ok=True)
        raise
    return destination


def _model_checksum_matches(path: Path) -> bool:
    expected = KRAKEN_MODEL_SHA256
    if expected:
        actual = hashlib.sha256(path.read_bytes()).hexdigest()
        return actual == expected.lower()
    digest = hashlib.md5(path.read_bytes(), usedforsecurity=False).hexdigest()
    return digest == KRAKEN_MODEL_MD5


def _kraken_model_path() -> Path:
    configured = os.environ.get("PAGESMITH_KRAKEN_RECOGNIZER")
    return (
        Path(configured).expanduser().resolve()
        if configured
        else MODEL_CACHE / KRAKEN_MODEL_NAME
    )


def _select_engine(requested: str, profile: str, health: dict[str, dict]) -> str:
    if requested != "auto":
        if requested not in health:
            raise EngineError(f"Unknown OCR engine: {requested}.")
        if not health[requested]["available"]:
            raise EngineError(
                f"{health[requested]['name']} is unavailable: {health[requested]['message']}"
            )
        return requested

    profile_routes = {
        "automatic": ("kraken", "paddle", "windows"),
        "printed": ("windows", "paddle", "kraken"),
        "handwritten": ("kraken",),
        "newspaper": ("paddle", "kraken", "windows"),
        "forms": ("paddle", "kraken", "windows"),
        "book": ("paddle", "kraken", "windows"),
    }
    for candidate in profile_routes.get(profile, profile_routes["automatic"]):
        if health.get(candidate, {}).get("available"):
            return candidate
    raise EngineError(
        "No OCR engine is ready for this profile. Install an engine or download its model."
    )


def _create_engine(engine: str, use_gpu: bool):
    if engine == "stub":
        return StubEngine()
    if engine == "kraken":
        return KrakenEngine(_kraken_model_path(), use_gpu)
    if engine == "paddle":
        return PaddleEngine(use_gpu)
    if engine == "windows":
        return WindowsEngine()
    raise EngineError(f"Unknown OCR engine: {engine}.")


def parse_alto(path: Path) -> dict:
    try:
        root = ElementTree.parse(path).getroot()
    except ElementTree.ParseError as exc:
        raise EngineError(f"Kraken returned invalid ALTO XML: {exc}") from exc

    namespace = root.tag.partition("}")[0].lstrip("{")
    prefix = f"{{{namespace}}}" if namespace else ""
    paragraphs: list[list[str]] = []
    all_lines: list[str] = []
    all_words: list[dict] = []
    blocks = list(root.iter(f"{prefix}TextBlock"))

    for block in blocks:
        records: list[dict] = []
        for line in block.iter(f"{prefix}TextLine"):
            pieces: list[str] = []
            line_words: list[dict] = []
            for child in list(line):
                if child.tag == f"{prefix}String":
                    content = child.attrib.get("CONTENT", "")
                    pieces.append(content)
                    if content.strip():
                        line_words.append(
                            {
                                "text": content,
                                "suggested_text": suggest_joined_word(content),
                                "confidence": _alto_float(child.attrib.get("WC")),
                                "box": _alto_box(child),
                            }
                        )
                elif child.tag == f"{prefix}SP":
                    pieces.append(" ")

            text = "".join(pieces).strip()
            if not text:
                continue
            records.append(
                {
                    "text": text,
                    "left": _alto_float(line.attrib.get("HPOS")) or 0.0,
                    "top": _alto_float(line.attrib.get("VPOS")) or 0.0,
                    "height": _alto_float(line.attrib.get("VHEIGHT"))
                    or _alto_float(line.attrib.get("HEIGHT"))
                    or 0.0,
                    "box": _alto_box(line),
                }
            )
            all_lines.append(text)
            all_words.extend(line_words)

        paragraphs.extend(_split_alto_paragraph(records))

    if not blocks:
        paragraphs = [[line] for line in all_lines]

    return {
        "text": "\n".join(all_lines) + ("\n" if all_lines else ""),
        "paragraphs": paragraphs,
        "words": all_words,
    }


def suggest_joined_word(text: str) -> str | None:
    candidate = text.strip()
    if (
        len(candidate) < 6
        or not candidate.isalpha()
    ):
        return None
    try:
        import wordninja
    except ImportError:
        return None

    parts = wordninja.split(candidate.lower())
    if (
        len(parts) < 2
        or len(parts) > 4
        or any(len(part) < 2 for part in parts)
        or "".join(parts).lower() != candidate.lower()
    ):
        return None
    suggestion = " ".join(parts)
    return suggestion if suggestion.casefold() != candidate.casefold() else None


def _split_alto_paragraph(records: list[dict]) -> list[list[str]]:
    if not records:
        return []

    heights = sorted(
        float(record["height"])
        for record in records
        if float(record["height"]) > 0
    )
    median_height = heights[len(heights) // 2] if heights else 0.0
    gap_threshold = max(48.0, median_height * 3.0)
    left_positions = sorted(float(record["left"]) for record in records)
    if left_positions:
        sample_size = max(1, len(left_positions) // 3)
        baseline_left = sum(left_positions[:sample_size]) / sample_size
    else:
        baseline_left = 0.0
    indent_threshold = max(16.0, median_height * 0.8)
    paragraphs: list[list[str]] = []
    current: list[str] = []
    previous_top: float | None = None
    previous_bottom: float | None = None

    for record in records:
        top = float(record["top"])
        bottom = top + float(record["height"])
        left = float(record["left"])
        large_vertical_gap = (
            previous_top is not None
            and previous_bottom is not None
            and top >= previous_top
            and top - previous_bottom > gap_threshold
        )
        paragraph_indent = (
            previous_top is not None
            and top > previous_top + max(4.0, median_height * 0.35)
            and left - baseline_left > indent_threshold
        )
        if (
            current
            and (large_vertical_gap or paragraph_indent)
        ):
            paragraphs.append(current)
            current = []
        current.append(str(record["text"]))
        previous_top = top
        previous_bottom = bottom

    if current:
        paragraphs.append(current)
    return paragraphs


def _alto_float(value: str | None) -> float | None:
    if value is None:
        return None
    try:
        return float(value)
    except ValueError:
        return None


def _alto_box(element: ElementTree.Element) -> list[float] | None:
    left = _alto_float(element.attrib.get("HPOS"))
    top = _alto_float(element.attrib.get("VPOS"))
    width = _alto_float(element.attrib.get("WIDTH"))
    height = _alto_float(element.attrib.get("VHEIGHT") or element.attrib.get("HEIGHT"))
    if None in (left, top, width, height):
        return None
    return [float(left), float(top), float(width), float(height)]


class StubEngine:
    hardware = "Controlled stub"

    def recognize(self, image_path: Path) -> dict:
        text = f"PageSmith controlled OCR stub for {image_path.name}"
        return {
            "text": text,
            "words": [
                {
                    "text": word,
                    "confidence": 1.0,
                    "box": None,
                }
                for word in text.split()
            ],
        }


class KrakenEngine:
    def __init__(self, model_path: Path, use_gpu: bool) -> None:
        if not model_path.exists():
            raise EngineError(
                f"Kraken model is missing: {model_path}. Use Manage Models to download it."
            )
        if importlib.util.find_spec("kraken") is None:
            raise EngineError("The optional Kraken runtime is not installed.")
        self._model_path = model_path
        self._use_gpu = use_gpu
        try:
            import torch

            if use_gpu and torch.cuda.is_available():
                self._device = "cuda"
                self._accelerator = "cuda"
                self.hardware = "CUDA"
            else:
                self._device = "cpu"
                self._accelerator = "cpu"
                self.hardware = "CPU fallback" if use_gpu else "CPU"
        except ImportError:
            self._device = "cpu"
            self._accelerator = "cpu"
            self.hardware = "CPU fallback"

    def recognize(self, image_path: Path) -> dict:
        output_path = image_path.with_suffix(".kraken.alto.xml")
        command = self._command(
            image_path,
            output_path,
            force_cpu=not self._use_gpu,
        )
        environment = os.environ.copy()
        environment["PYTHONUTF8"] = "1"
        environment["PYTHONIOENCODING"] = "utf-8"
        try:
            completed = subprocess.run(
                command,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                env=environment,
                check=False,
                timeout=3600,
            )
        except subprocess.TimeoutExpired as exc:
            raise EngineError("Kraken recognition timed out after one hour.") from exc
        except OSError as exc:
            raise EngineError(f"The Kraken command could not be started: {exc}") from exc

        if completed.returncode != 0 and self._use_gpu and self.hardware != "CPU":
            self.hardware = "CPU fallback"
            command = self._command(image_path, output_path, force_cpu=True)
            completed = subprocess.run(
                command,
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                env=environment,
                check=False,
                timeout=3600,
            )

        if completed.returncode != 0:
            details = (completed.stderr or completed.stdout).strip()
            raise EngineError(
                "Kraken recognition failed."
                + (f" {details}" if details else "")
            )
        if not output_path.exists():
            raise EngineError("Kraken exited successfully without producing OCR text.")

        return parse_alto(output_path)

    def _command(
        self,
        image_path: Path,
        output_path: Path,
        *,
        force_cpu: bool = False,
    ) -> list[str]:
        executable = os.environ.get("PAGESMITH_KRAKEN_COMMAND")
        if executable:
            launcher = [executable]
        else:
            scripts_directory = Path(sys.executable).resolve().parent
            windows_executable = scripts_directory / "kraken.exe"
            unix_executable = scripts_directory / "kraken"
            if windows_executable.exists():
                launcher = [str(windows_executable)]
            elif unix_executable.exists():
                launcher = [str(unix_executable)]
            else:
                launcher = [sys.executable, "-m", "kraken.kraken"]

        command = [
            *launcher,
            "-a",
            "-i",
            str(image_path),
            str(output_path),
        ]
        if force_cpu:
            command.extend(["-d", "cpu"])
        command.extend(
            [
                "segment",
                "-bl",
                "ocr",
                "-m",
                str(self._model_path),
            ]
        )
        return command


class PaddleEngine:
    def __init__(self, use_gpu: bool) -> None:
        try:
            import paddle
            from paddleocr import PaddleOCR
        except ImportError as exc:
            raise EngineError("The optional PaddleOCR runtime is not installed.") from exc

        use_cuda = use_gpu and paddle.device.is_compiled_with_cuda()
        self.hardware = "CUDA" if use_cuda else ("CPU fallback" if use_gpu else "CPU")
        self._ocr = PaddleOCR(
            lang="en",
            device="gpu" if use_cuda else "cpu",
            use_doc_orientation_classify=False,
            use_doc_unwarping=False,
            use_textline_orientation=True,
            enable_mkldnn=False,
        )

    def recognize(self, image_path: Path) -> dict:
        try:
            result = self._ocr.predict(str(image_path))
        except Exception as exc:
            raise EngineError(f"PaddleOCR recognition failed: {exc}") from exc

        lines: list[str] = []
        words: list[dict] = []
        for page in result or []:
            texts = _mapping_value(page, "rec_texts") or []
            scores = _mapping_value(page, "rec_scores") or []
            boxes = _mapping_value(page, "rec_polys") or []
            for index, text in enumerate(texts):
                lines.append(str(text))
                confidence = float(scores[index]) if index < len(scores) else None
                box = boxes[index] if index < len(boxes) else None
                points = (
                    [float(value) for point in box for value in point]
                    if box is not None
                    else None
                )
                words.append(
                    {
                        "text": str(text),
                        "confidence": confidence,
                        "box": points,
                    }
                )
        return {"text": "\n".join(lines), "words": words}


def _mapping_value(value, name: str):
    if isinstance(value, dict):
        return value.get(name)
    return getattr(value, name, None)


class WindowsEngine:
    hardware = "Windows OCR"

    def recognize(self, image_path: Path) -> dict:
        import asyncio

        try:
            return asyncio.run(self._recognize_async(image_path))
        except Exception as exc:
            raise EngineError(f"Windows OCR recognition failed: {exc}") from exc

    async def _recognize_async(self, image_path: Path) -> dict:
        from winsdk.windows.graphics.imaging import BitmapDecoder
        from winsdk.windows.media.ocr import OcrEngine
        from winsdk.windows.storage import FileAccessMode, StorageFile

        engine = OcrEngine.try_create_from_user_profile_languages()
        if engine is None:
            raise EngineError(
                "Windows OCR is unavailable for the installed user languages."
            )
        file = await StorageFile.get_file_from_path_async(str(image_path))
        stream = await file.open_async(FileAccessMode.READ)
        decoder = await BitmapDecoder.create_async(stream)
        bitmap = await decoder.get_software_bitmap_async()
        result = await engine.recognize_async(bitmap)

        lines: list[str] = []
        words: list[dict] = []
        for line in result.lines:
            line_words = [word.text for word in line.words]
            lines.append(" ".join(line_words))
            for word in line.words:
                rectangle = word.bounding_rect
                box = [
                    float(rectangle.x),
                    float(rectangle.y),
                    float(rectangle.width),
                    float(rectangle.height),
                ]
                words.append(
                    {
                        "text": word.text,
                        "confidence": None,
                        "box": box,
                    }
                )
        return {"text": "\n".join(lines), "words": words}
