#!/usr/bin/env python3
"""Verify or fetch pinned native voice binaries into QSB/Native/."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import subprocess
import sys
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent
DEFAULT_DEST = REPO_ROOT / "QSB" / "Native"
MANIFEST_PATH = HERE / "manifest.json"
SUMS_PATH = HERE / "SHA256SUMS.txt"


def sha256sum(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def load_sums(path: Path) -> dict[str, str]:
    sums: dict[str, str] = {}
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        digest, name = line.split(None, 1)
        name = name.lstrip("*").strip()
        if "/" in name or "\\" in name or name in ("", ".", ".."):
            raise SystemExit(f"invalid filename in {path}: {name!r}")
        sums[name] = digest.lower()
    if not sums:
        raise SystemExit(f"no checksum entries found in {path}")
    return sums


def download_release_asset(repo: str, tag: str, name: str, dest: Path) -> None:
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    dest.parent.mkdir(parents=True, exist_ok=True)
    if token:
        api_url = f"https://api.github.com/repos/{repo}/releases/tags/{tag}"
        req = urllib.request.Request(
            api_url,
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/vnd.github+json",
                "User-Agent": "qsb-fetch-native",
            },
        )
        with urllib.request.urlopen(req, timeout=60) as resp:
            release = json.loads(resp.read().decode("utf-8"))
        asset = next((a for a in release.get("assets", []) if a.get("name") == name), None)
        if not asset:
            raise SystemExit(f"asset {name!r} not found in release {repo}@{tag}")
        dl_req = urllib.request.Request(
            asset["url"],
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/octet-stream",
                "User-Agent": "qsb-fetch-native",
            },
        )
        with urllib.request.urlopen(dl_req, timeout=180) as resp, dest.open("wb") as out:
            while chunk := resp.read(1024 * 1024):
                out.write(chunk)
        return

    url = f"https://github.com/{repo}/releases/download/{tag}/{name}"
    print(f"downloading {url}")
    with urllib.request.urlopen(url, timeout=180) as resp, dest.open("wb") as out:
        while chunk := resp.read(1024 * 1024):
            out.write(chunk)


def verify_attestation(repo: str, target: Path) -> None:
    cmd = ["gh", "attestation", "verify", str(target), "--repo", repo]
    subprocess.run(cmd, check=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dest", default=str(DEFAULT_DEST), help="Target directory (default: QSB/Native)")
    parser.add_argument("--sums", default=str(SUMS_PATH), help="Path to SHA256SUMS.txt")
    parser.add_argument("--repo", default=os.environ.get("GITHUB_REPOSITORY", ""), help="GitHub owner/repo")
    parser.add_argument("--tag", default="", help="Release tag override (default: manifest release_tag)")
    parser.add_argument("--verify-only", action="store_true", help="Fail if any file is missing instead of downloading")
    parser.add_argument("--force-download", action="store_true", help="Always download from Release even if present locally")
    parser.add_argument("--verify-attestation", action="store_true", help="Run gh attestation verify on downloaded files")
    args = parser.parse_args()

    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
    tag = args.tag or manifest["release_tag"]
    dest_dir = Path(args.dest)
    sums = load_sums(Path(args.sums))

    missing: list[str] = []
    downloaded: list[Path] = []
    for name, expected in sorted(sums.items()):
        target = dest_dir / name
        if args.force_download or not target.is_file():
            if args.verify_only:
                missing.append(name)
                continue
            if not args.repo:
                raise SystemExit(
                    f"missing {target}; set --repo owner/name (or GITHUB_REPOSITORY) to download from release {tag}"
                )
            download_release_asset(args.repo, tag, name, target)
            downloaded.append(target)

        actual = sha256sum(target)
        if actual != expected:
            raise SystemExit(
                f"SHA256 mismatch for {target}:\n  expected: {expected}\n  actual:   {actual}"
            )
        if args.verify_attestation and target in downloaded:
            verify_attestation(args.repo, target)
        print(f"OK {name} ({actual[:12]}...)")

    if missing:
        raise SystemExit(f"missing native files in {dest_dir}: {', '.join(missing)}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
