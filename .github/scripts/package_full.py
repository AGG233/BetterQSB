#!/usr/bin/env python3
"""Build the full install zip and SHA256SUMS from the Release build output."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import sys
import zipfile
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
MOD_NAME = "Raicuparta.QuantumSpaceBuddies"

REQUIRED_FILES = (
    "QSB.dll",
    "QSB-NH.dll",
    "QSBPatcher.exe",
    "SteamTransport.dll",
    "SteamRerouter.exe",
    "manifest.json",
    "default-config.json",
    "Mirror.dll",
    "UniTask.dll",
    "AssetBundles/qsb_network",
    "Translations/en.json",
)


def sha256sum(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def resolve(value: str) -> Path:
    path = Path(value)
    return path if path.is_absolute() else REPO_ROOT / path


def package_version() -> str:
    manifest = json.loads((REPO_ROOT / "QSB" / "manifest.json").read_text(encoding="utf-8-sig"))
    source = (REPO_ROOT / "QSB" / "Player" / "Messages" / "PlayerJoinMessage.cs").read_text(
        encoding="utf-8-sig"
    )
    match = re.search(r'PatchVersion\s*=\s*"([^"]+)"', source)
    if not match:
        raise SystemExit("could not find PatchVersion in PlayerJoinMessage.cs")
    return f"{manifest['version']}-{match.group(1)}"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--full-dir", default="QSB-NH/bin/Release")
    parser.add_argument("--overlay-zip", default="QSB/bin/Raicuparta.QuantumSpaceBuddies-overlay.zip")
    parser.add_argument("--output-dir", default="dist")
    args = parser.parse_args()

    full_dir = resolve(args.full_dir)
    overlay_zip = resolve(args.overlay_zip)
    output_dir = resolve(args.output_dir)

    missing = [name for name in REQUIRED_FILES if not (full_dir / name).is_file()]
    if missing:
        raise SystemExit(f"full install source is incomplete in {full_dir}: missing {', '.join(missing)}")
    if not overlay_zip.is_file():
        raise SystemExit(f"overlay zip not found: {overlay_zip}")

    output_dir.mkdir(parents=True, exist_ok=True)
    full_zip = output_dir / f"{MOD_NAME}-{package_version()}.zip"
    if full_zip.exists():
        full_zip.unlink()

    files = sorted(
        path
        for path in full_dir.rglob("*")
        if path.is_file() and path.relative_to(full_dir).as_posix() != "config.json"
    )
    with zipfile.ZipFile(full_zip, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path in files:
            archive.write(path, f"{MOD_NAME}/{path.relative_to(full_dir).as_posix()}")

    checksum_files = sorted((overlay_zip, full_zip), key=lambda path: path.name)
    sums = "".join(f"{sha256sum(path)}  {path.name}\n" for path in checksum_files)
    sums_path = output_dir / "SHA256SUMS.txt"
    sums_path.write_text(sums, encoding="utf-8")

    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write("### SHA256\n\n```\n" + sums + "```\n")

    print(f"full install package: {full_zip}")
    print(f"checksums: {sums_path}")
    print(sums, end="")
    return 0


if __name__ == "__main__":
    sys.exit(main())
