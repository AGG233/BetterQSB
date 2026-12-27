#!/usr/bin/env python3
"""Patch upstream gtcrn-wasm/build/gtcrn_dsp.c for Windows DLL export and reset."""

from __future__ import annotations

import sys
from pathlib import Path

API_HEADER = """#ifdef _WIN32
#define GTCRN_API __declspec(dllexport)
#else
#define GTCRN_API
#endif
#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif"""

RESET_FN = """
GTCRN_API
void gtcrn_reset(GtcrnState *st) {
  if (!st) return;
  memset(st->in_buf, 0, sizeof(st->in_buf));
  memset(st->ola_tail, 0, sizeof(st->ola_tail));
  memset(st->conv, 0, sizeof(st->conv));
  memset(st->conv_o, 0, sizeof(st->conv_o));
  memset(st->tra, 0, sizeof(st->tra));
  memset(st->tra_o, 0, sizeof(st->tra_o));
  memset(st->inter, 0, sizeof(st->inter));
  memset(st->inter_o, 0, sizeof(st->inter_o));
  memset(st->down_history, 0, sizeof(st->down_history));
  memset(st->up_history, 0, sizeof(st->up_history));
}
"""


def main() -> int:
    if len(sys.argv) != 3:
        print(f"usage: {sys.argv[0]} <input gtcrn_dsp.c> <output gtcrn_win.c>", file=sys.stderr)
        return 2

    src_path = Path(sys.argv[1])
    dst_path = Path(sys.argv[2])
    src = src_path.read_text(encoding="utf-8")

    if "#include <emscripten.h>" not in src:
        raise SystemExit("anchor '#include <emscripten.h>' not found in gtcrn_dsp.c")
    if "EMSCRIPTEN_KEEPALIVE" not in src:
        raise SystemExit("anchor 'EMSCRIPTEN_KEEPALIVE' not found in gtcrn_dsp.c")

    src = src.replace("#include <emscripten.h>", API_HEADER, 1)
    src = src.replace("EMSCRIPTEN_KEEPALIVE", "GTCRN_API")

    if "void gtcrn_reset(" not in src:
        anchor = "GTCRN_API\nvoid gtcrn_process("
        if anchor not in src:
            raise SystemExit(f"anchor {anchor!r} not found in gtcrn_dsp.c")
        src = src.replace(anchor, RESET_FN + "\n" + anchor, 1)

    dst_path.parent.mkdir(parents=True, exist_ok=True)
    dst_path.write_text(src, encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
