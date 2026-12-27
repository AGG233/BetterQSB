#!/usr/bin/env python3
"""Patch upstream LocalVQE/ggml/CMakeLists.txt for static MinGW Windows DLL build."""

from __future__ import annotations

import sys
from pathlib import Path

OLD_ARCH = 'elseif(CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64|AMD64|amd64")'
NEW_ARCH = """elseif(MINGW)
    set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
    set(GGML_BACKEND_DL OFF CACHE BOOL "" FORCE)
    set(GGML_CPU_ALL_VARIANTS OFF CACHE BOOL "" FORCE)
    set(GGML_NATIVE OFF CACHE BOOL "" FORCE)
    set(GGML_STATIC ON CACHE BOOL "" FORCE)
    set(GGML_OPENMP OFF CACHE BOOL "" FORCE)
    set(GGML_SSE42 ON CACHE BOOL "" FORCE)
    set(GGML_AVX OFF CACHE BOOL "" FORCE)
    set(GGML_AVX2 OFF CACHE BOOL "" FORCE)
    set(GGML_FMA OFF CACHE BOOL "" FORCE)
    set(GGML_F16C OFF CACHE BOOL "" FORCE)
elseif(CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64|AMD64|amd64")"""

OLD_SHARED = "    set_target_properties(localvqe_shared PROPERTIES"
NEW_SHARED = """    if(MINGW)
        set_target_properties(localvqe_shared PROPERTIES PREFIX "")
        target_link_options(localvqe_shared PRIVATE -static -static-libgcc -static-libstdc++ -s)
    endif()
    set_target_properties(localvqe_shared PROPERTIES"""


def main() -> int:
    if len(sys.argv) not in (2, 3):
        print(f"usage: {sys.argv[0]} <CMakeLists.txt> [output]", file=sys.stderr)
        return 2

    src_path = Path(sys.argv[1])
    dst_path = Path(sys.argv[2]) if len(sys.argv) == 3 else src_path
    txt = src_path.read_text(encoding="utf-8")

    if "elseif(MINGW)" not in txt:
        if OLD_ARCH not in txt:
            raise SystemExit(f"anchor {OLD_ARCH!r} not found in CMakeLists.txt")
        txt = txt.replace(OLD_ARCH, NEW_ARCH, 1)

    if "target_link_options(localvqe_shared PRIVATE -static -static-libgcc -static-libstdc++ -s)" not in txt:
        if OLD_SHARED not in txt:
            raise SystemExit(f"anchor {OLD_SHARED!r} not found in CMakeLists.txt")
        txt = txt.replace(OLD_SHARED, NEW_SHARED, 1)

    dst_path.parent.mkdir(parents=True, exist_ok=True)
    dst_path.write_text(txt, encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
