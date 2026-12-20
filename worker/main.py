from __future__ import annotations

import json
import sys
from pathlib import Path

from pagesmith_worker.document import inspect_document
from pagesmith_worker.engines import (
    engine_health,
    ensure_kraken_model,
    recognize_document,
)
from pagesmith_worker.exporting import export_document
from pagesmith_worker.protocol import emit_error, emit_result, report_progress


def _read_request() -> dict:
    line = sys.stdin.readline()
    if not line:
        raise ValueError("No worker request was supplied.")
    request = json.loads(line)
    if not isinstance(request, dict):
        raise ValueError("The worker request must be a JSON object.")
    return request


def _dispatch(request: dict) -> None:
    action = request.get("action")
    if action == "health":
        emit_result({"python_version": sys.version.split()[0], "engines": engine_health()})
        return
    if action == "inspect":
        file_path = _required_path(request, "file_path")
        preview_directory = _required_path(request, "preview_directory")
        result = inspect_document(
            file_path,
            preview_directory,
            dpi=int(request.get("dpi", 200)),
            progress=report_progress,
        )
        emit_result(result)
        return
    if action == "prepare-model":
        engine = str(request.get("engine", "")).lower()
        if engine != "kraken":
            raise ValueError(f"No downloadable model is configured for {engine!r}.")
        model = ensure_kraken_model(report_progress)
        emit_result({"engine": engine, "model_path": str(model)})
        return
    if action == "ocr":
        file_path = _required_path(request, "file_path")
        preview_directory = _required_path(request, "preview_directory")
        pages = request.get("pages")
        options = request.get("options")
        if not isinstance(pages, list) or not isinstance(options, dict):
            raise ValueError("OCR requires page and option objects.")
        emit_result(
            recognize_document(
                file_path,
                preview_directory,
                pages,
                options,
                progress=report_progress,
            )
        )
        return
    if action == "export":
        pages = request.get("pages")
        if not isinstance(pages, list):
            raise ValueError("Export requires page objects.")
        source_path = _required_path(request, "source_path")
        output_path = _required_path(request, "output_path")
        emit_result(
            export_document(
                request.get("format", ""),
                source_path,
                output_path,
                pages,
                bool(request.get("overwrite", False)),
                progress=report_progress,
            )
        )
        return
    raise ValueError(f"Unsupported worker action: {action!r}.")


def _required_path(request: dict, name: str) -> Path:
    value = request.get(name)
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"Missing required path: {name}.")
    return Path(value).expanduser().resolve()


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    try:
        _dispatch(_read_request())
        return 0
    except KeyboardInterrupt:
        emit_error("The worker was cancelled.")
        return 130
    except Exception as exc:
        emit_error(str(exc))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
