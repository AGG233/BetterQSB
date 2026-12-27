# Native Voice Libraries (`native-src/`)

This directory holds the minimal C/Rust shim sources, patches, and pinned upstream metadata required to reproducibly cross-compile the Windows x64 voice DSP DLLs bundled in `QSB/Native/`:

- `aec3.dll` — `aec3-ffi/` wrapping `dignifiedquire/sonora` (BSD-3-Clause)
- `speexaec.dll` — `speexaec/` wrapping `xiph/speexdsp` (BSD-3-Clause)
- `gtcrn.dll` — `gtcrn/patch_gtcrn_dsp.py` patching `sapphi-red/gtcrn-wasm` (MIT)
- `localvqe.dll` — `localvqe/` toolchain + CMake patch for `localai-org/LocalVQE` (Apache-2.0)
- `localvqe-v1.2-1.3M-f32.gguf` — pinned by SHA256 in `manifest.json`
- `purevox.dll` — `purevox-capi/` (with `Cargo.lock`) wrapping `a2heng/purevox_denoise_rust` (BSD-3-Clause)

`deepfilter.dll` (DeepFilterNet, optional LADSPA) is not built or bundled here; users can install it separately if desired.

## Local Build (Linux + MinGW-w64)

```bash
bash native-src/build_native.sh --out dist-native
```

The build requires `git`, `python3`, `cmake`, `curl`, `cargo`, `rustup` (with the `x86_64-pc-windows-gnu` target), `uv` and `mingw-w64` (`x86_64-w64-mingw32-gcc`/`g++`/`objdump`).
GTCRN also builds `onnx2c` on the Linux host. On Ubuntu, install `build-essential protobuf-compiler libprotobuf-dev` for the host compiler, `protoc` and the Protobuf C++ library.

## GitHub Actions Two-Stage Flow

1. **Build & publish native assets**: Run `.github/workflows/build-native.yml` (manual `workflow_dispatch`, or automatically verified on pushes touching `native-src/**`).
   - Builds all 5 DLLs on `ubuntu-latest` from pinned commits in `manifest.json`.
   - Verifies exported C ABI symbols and model SHA256.
   - Generates SLSA provenance via `actions/attest-build-provenance`.
   - On `workflow_dispatch`, publishes the outputs and `SHA256SUMS.txt` to the pinned Release tag (`native-v1`).
2. **Verify & reuse in CI / Release**: `build.yaml` and `release.yml` run `python native-src/fetch_native.py` before `dotnet build`.
   - During transition (while binaries remain tracked in `QSB/Native/`), existing files are SHA256-verified against `native-src/SHA256SUMS.txt`.
   - Once `native-v1` is published, you can stop tracking `QSB/Native/*.dll` and `QSB/Native/*.gguf` (uncommenting the rules in `.gitignore`) and commit the Actions-generated `SHA256SUMS.txt`; CI will download them from `native-v1` and verify SHA256 automatically.
