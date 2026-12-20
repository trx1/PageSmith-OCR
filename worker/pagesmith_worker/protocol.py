from __future__ import annotations

import json
import sys
from typing import Any


def _emit(payload: dict[str, Any]) -> None:
    sys.stdout.write(json.dumps(payload, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def emit_result(data: Any) -> None:
    _emit({"type": "result", "data": data})


def emit_error(message: str) -> None:
    _emit({"type": "error", "message": message})


def report_progress(message: str, current: int = 0, total: int = 0) -> None:
    _emit(
        {
            "type": "progress",
            "message": message,
            "current": current,
            "total": total,
        }
    )
