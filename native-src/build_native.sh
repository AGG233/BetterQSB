#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MANIFEST="$SCRIPT_DIR/manifest.json"
OUT_DIR="${PWD}/dist-native"
WORK_DIR="${PWD}/.native-build-work"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --out) OUT_DIR="$2"; shift 2 ;;
    --work) WORK_DIR="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

mkdir -p "$OUT_DIR" "$WORK_DIR"
# GTCRN links from inside its source tree. Resolve CLI paths before changing directories.
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
WORK_DIR="$(cd "$WORK_DIR" && pwd)"

require_cmd() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "missing required tool: $1" >&2
    exit 1
  fi
}

require_cmd git
require_cmd python3
require_cmd cmake
require_cmd protoc
require_cmd curl
require_cmd cargo
require_cmd rustup
require_cmd uv
require_cmd x86_64-w64-mingw32-gcc
require_cmd x86_64-w64-mingw32-g++
require_cmd x86_64-w64-mingw32-objdump

manifest_get() {
  python3 -c '
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
cur = data
for k in sys.argv[2:]:
    cur = cur[k]
if isinstance(cur, list):
    print("\n".join(cur))
elif isinstance(cur, bool):
    print("true" if cur else "false")
else:
    print(cur)
' "$MANIFEST" "$@"
}

clone_pinned() {
  local key="$1"
  local dest="$2"
  local url commit recurse
  url="$(manifest_get upstreams "$key" url)"
  commit="$(manifest_get upstreams "$key" commit)"
  recurse="$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1]))["upstreams"][sys.argv[2]]; print("true" if d.get("recurse_submodules") else "false")' "$MANIFEST" "$key")"

  if [[ -d "$dest/.git" ]] && [[ "$(git -C "$dest" rev-parse HEAD 2>/dev/null || true)" == "$commit" ]]; then
    echo "using cached $key @ ${commit:0:12}"
  else
    rm -rf "$dest"
    mkdir -p "$dest"
    git -C "$dest" init -q
    git -C "$dest" remote add origin "$url"
    git -C "$dest" fetch --depth 1 origin "$commit"
    git -C "$dest" checkout -q FETCH_HEAD
  fi

  # A cached checkout may have been interrupted before initializing submodules.
  if [[ "$recurse" == "true" ]]; then
    git -C "$dest" submodule update --init --recursive --depth 1
  else
    local subs
    subs="$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1]))["upstreams"][sys.argv[2]]; print("\n".join(d.get("submodules", [])))' "$MANIFEST" "$key")"
    if [[ -n "$subs" ]]; then
      while IFS= read -r sub; do
        if [[ -z "$sub" ]]; then continue; fi
        git -C "$dest" submodule update --init --depth 1 "$sub"
        if [[ "$sub" == "build/onnx2c" ]]; then
          # onnx2c needs its own submodules, but only the .proto file from ONNX.
          git -C "$dest/$sub" submodule update --init --depth 1
        fi
      done <<< "$subs"
    fi
  fi
}

check_exports() {
  local dll_name="$1"
  local dll_path="$OUT_DIR/$dll_name"
  local exports
  exports="$(x86_64-w64-mingw32-objdump -p "$dll_path")"
  while IFS= read -r sym; do
    [[ -z "$sym" ]] && continue
    if ! grep -qE "[[:space:]]${sym}([[:space:]]|\$)" <<< "$exports"; then
      echo "ERROR: $dll_name is missing required export: $sym" >&2
      exit 1
    fi
  done < <(manifest_get exports "$dll_name")
  echo "exports OK: $dll_name"
}

echo "==> Cloning pinned upstream repositories"
clone_pinned purevox_denoise_rust "$WORK_DIR/purevox_denoise_rust"
clone_pinned speexdsp "$WORK_DIR/speexdsp"
clone_pinned sonora "$WORK_DIR/sonora"
clone_pinned gtcrn_wasm "$WORK_DIR/gtcrn-wasm"
clone_pinned localvqe "$WORK_DIR/LocalVQE"

echo "==> Downloading and verifying LocalVQE model"
MODEL_NAME="localvqe-v1.2-1.3M-f32.gguf"
MODEL_URL="$(manifest_get models "$MODEL_NAME" url)"
MODEL_SHA="$(manifest_get models "$MODEL_NAME" sha256)"
if [[ ! -s "$OUT_DIR/$MODEL_NAME" ]]; then
  curl -fsSL -o "$OUT_DIR/$MODEL_NAME" "$MODEL_URL"
fi
echo "$MODEL_SHA  $OUT_DIR/$MODEL_NAME" | sha256sum -c -

echo "==> Building speexaec.dll"
mkdir -p "$WORK_DIR/speex_inc/speex"
cp "$SCRIPT_DIR/speexaec/speexdsp_config_types.h" "$WORK_DIR/speex_inc/speex/speexdsp_config_types.h"
x86_64-w64-mingw32-gcc -O3 -msse2 -DFLOATING_POINT -DUSE_KISS_FFT -DEXPORT= \
  -I"$WORK_DIR/speex_inc" \
  -I"$WORK_DIR/speexdsp/include" \
  -I"$WORK_DIR/speexdsp/libspeexdsp" \
  -shared -static-libgcc -s \
  "$SCRIPT_DIR/speexaec/speexaec_wrapper.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/mdf.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/preprocess.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/fftwrap.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/kiss_fft.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/kiss_fftr.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/filterbank.c" \
  "$WORK_DIR/speexdsp/libspeexdsp/smallft.c" \
  -o "$OUT_DIR/speexaec.dll" -lm

echo "==> Building aec3.dll"
rm -rf "$WORK_DIR/aec3-ffi"
cp -r "$SCRIPT_DIR/aec3-ffi" "$WORK_DIR/aec3-ffi"
(
  cd "$WORK_DIR/aec3-ffi"
  CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=x86_64-w64-mingw32-gcc \
  RUSTFLAGS="-C target-feature=+crt-static" \
  cargo build --release --target x86_64-pc-windows-gnu
)
cp "$WORK_DIR/aec3-ffi/target/x86_64-pc-windows-gnu/release/aec3.dll" "$OUT_DIR/aec3.dll"

echo "==> Building purevox.dll"
if ! git -C "$WORK_DIR/purevox_denoise_rust" apply --reverse --check "$SCRIPT_DIR/purevox-capi/from_bytes.patch" >/dev/null 2>&1; then
  git -C "$WORK_DIR/purevox_denoise_rust" apply "$SCRIPT_DIR/purevox-capi/from_bytes.patch"
fi
rm -rf "$WORK_DIR/purevox-capi"
cp -r "$SCRIPT_DIR/purevox-capi" "$WORK_DIR/purevox-capi"
(
  cd "$WORK_DIR/purevox-capi"
  CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=x86_64-w64-mingw32-gcc \
  RUSTFLAGS="-C target-feature=+crt-static" \
  cargo build --release --locked --target x86_64-pc-windows-gnu
)
cp "$WORK_DIR/purevox-capi/target/x86_64-pc-windows-gnu/release/purevox.dll" "$OUT_DIR/purevox.dll"

echo "==> Building gtcrn.dll"
(
  cd "$WORK_DIR/gtcrn-wasm/build"
  mkdir -p out
  uv run rewrite_gru.py gtcrn/stream/onnx_models/gtcrn_simple.onnx out
  cmake -S onnx2c -B out/onnx2c-build -DCMAKE_BUILD_TYPE=Release
  cmake --build out/onnx2c-build --parallel --target onnx2c
  for i in 0 1 2; do
    out/onnx2c-build/onnx2c "out/gtcrn_part$i.onnx" > "out/gtcrn_part$i.c"
  done
  python3 "$SCRIPT_DIR/gtcrn/patch_gtcrn_dsp.py" gtcrn_dsp.c out/gtcrn_win.c
  for i in 0 1 2; do
    x86_64-w64-mingw32-gcc -O3 -msse2 -c "-Dentry=entry_p$i" "out/gtcrn_part$i.c" -o "out/win_part$i.o"
  done
  x86_64-w64-mingw32-gcc -O3 -msse2 -DPFFFT_STATIC_DEFINE \
    -Ipffft/include/pffft \
    -shared -static-libgcc -s \
    out/win_part0.o out/win_part1.o out/win_part2.o \
    out/gtcrn_glue.c out/gtcrn_gru_weights.c gtcrn_gru.c out/gtcrn_win.c \
    pffft/src/pffft.c pffft/src/pffft_common.c \
    -o "$OUT_DIR/gtcrn.dll" -lm
)

echo "==> Building localvqe.dll"
python3 "$SCRIPT_DIR/localvqe/patch_cmake.py" "$WORK_DIR/LocalVQE/ggml/CMakeLists.txt"
cmake -S "$WORK_DIR/LocalVQE/ggml" -B "$WORK_DIR/localvqe-win-build" \
  -DCMAKE_TOOLCHAIN_FILE="$SCRIPT_DIR/localvqe/mingw64.cmake" \
  -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_SHARED_LINKER_FLAGS="-static -static-libgcc -static-libstdc++ -s" \
  -DLOCALVQE_BUILD_SHARED=ON \
  -DLOCALVQE_CUDA=OFF \
  -DLOCALVQE_VULKAN=OFF
cmake --build "$WORK_DIR/localvqe-win-build" --parallel --target localvqe_shared
if [[ -f "$WORK_DIR/localvqe-win-build/localvqe.dll" ]]; then
  cp "$WORK_DIR/localvqe-win-build/localvqe.dll" "$OUT_DIR/localvqe.dll"
else
  cp "$WORK_DIR/localvqe-win-build/liblocalvqe.dll" "$OUT_DIR/localvqe.dll"
fi

echo "==> Copying licenses"
cp "$WORK_DIR/purevox_denoise_rust/LICENSE" "$OUT_DIR/PureVox-LICENSE.txt"
cp "$WORK_DIR/speexdsp/COPYING" "$OUT_DIR/SpeexDSP-LICENSE.txt"
cp "$WORK_DIR/sonora/LICENSE" "$OUT_DIR/Sonora-LICENSE.txt"
cp "$WORK_DIR/gtcrn-wasm/LICENSE" "$OUT_DIR/GTCRN-LICENSE.txt"
cp "$WORK_DIR/LocalVQE/LICENSE" "$OUT_DIR/LocalVQE-LICENSE.txt"

echo "==> Verifying exported C ABI symbols"
for dll in purevox.dll speexaec.dll aec3.dll gtcrn.dll localvqe.dll; do
  check_exports "$dll"
done

echo "==> Generating SHA256SUMS.txt"
(
  cd "$OUT_DIR"
  sha256sum aec3.dll gtcrn.dll localvqe-v1.2-1.3M-f32.gguf localvqe.dll purevox.dll speexaec.dll > SHA256SUMS.txt
)
cat "$OUT_DIR/SHA256SUMS.txt"
ls -lh "$OUT_DIR"
