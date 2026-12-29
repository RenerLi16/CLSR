#!/usr/bin/env python3
"""Copies the room service and the few shared sources it compiles into one new folder that builds on its own.

    python3 -B backend/rooms/deploy/make_bundle.py [--out FOLDER]

The default is Builds/CLSR-Rooms-<UTC time>, which Git ignores. An existing folder is never changed. Only the files named
below are copied: no game build, research file, key, environment file, note or test. BUNDLE.txt lists each file with its
SHA-256. The folder can be the root of a separate PRIVATE repository; it holds the scored map with its hidden values."""

import argparse
import hashlib
import shutil
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
ROOMS = ROOT / "backend" / "rooms"
OWN = ("*.cs", "Rooms/*.cs", "Storage/*.cs", "Support/*.cs", "Research/*.cs", "Http/*.cs", "Clsr.Rooms.csproj", "packages.lock.json")
SHARED = {
    "shared/ScenarioAssetLoader.cs": ROOT / "Tools" / "CLSR.Offline" / "ScenarioAssetLoader.cs",
    "shared/S3_CedarValley.asset": ROOT / "Assets" / "Scenario Data" / "S3_CedarValley.asset",
    "shared/board_cedar_four_round_v5.json": ROOT / "backend" / "stage5" / "resources" / "board_cedar_four_round_v5.json",  # the release board
    "shared/board_cedar_four_round_v3.json": ROOT / "backend" / "stage5" / "resources" / "board_cedar_four_round_v3.json",
    "shared/board_cedar_four_round_v4_dev.json": ROOT / "backend" / "stage5" / "resources" / "board_cedar_four_round_v4_dev.json",
    "shared/zh-Hans.txt": ROOT / "Assets" / "Resources" / "CLSRText" / "zh-Hans.txt",
    "Dockerfile": ROOMS / "deploy" / "Dockerfile",
    ".dockerignore": ROOMS / "deploy" / "dockerignore",
}


def files():
    for pattern in OWN:
        found = sorted(ROOMS.glob(pattern))
        if not found:
            raise SystemExit(f"Nothing matches {pattern} in {ROOMS}.")
        for path in found:
            yield str(path.relative_to(ROOMS)).replace("\\", "/"), path
    for path in sorted((ROOT / "Assets" / "Scripts" / "Core").glob("*.cs")):
        yield "shared/Core/" + path.name, path
    yield from SHARED.items()


def main():
    ap = argparse.ArgumentParser(description="Make a self-contained deployment folder of the room service.")
    ap.add_argument("--out", type=Path)
    args = ap.parse_args()
    now = datetime.now(timezone.utc)
    out = args.out or ROOT / "Builds" / f"CLSR-Rooms-{now:%Y%m%d-%H%M%S}"
    if out.exists():
        raise SystemExit(f"{out} already exists. Choose a new folder.")
    lines = []
    for name, source in files():
        if not source.is_file():
            raise SystemExit(f"Missing: {source}")
        target = out / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
        lines.append(f"{hashlib.sha256(target.read_bytes()).hexdigest()}  {name}")
    (out / "BUNDLE.txt").write_text(f"CLSR room service, made {now:%Y-%m-%d %H:%M:%S} UTC\nBuild context and Dockerfile: this folder\n\n" + "\n".join(lines) + "\n", encoding="utf-8")
    print(f"{out}: {len(lines)} files")
    return 0


if __name__ == "__main__":
    sys.exit(main())
