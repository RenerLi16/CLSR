#!/usr/bin/env python3
"""Copies the hosted support service into one new folder that is a complete Docker build context. Local only: it builds
nothing, sends nothing and changes no other folder or Git repository.

    python3 -B backend/stage5/deploy/make_context.py [--out FOLDER]

The default is Builds/CLSR-Support-<UTC time>, which Git ignores. An existing folder is never changed. The files keep the
paths that backend/stage5/deploy/Dockerfile names, so the host builds it like the project itself:

    root directory / context: the folder.  Dockerfile: backend/stage5/deploy/Dockerfile

RUNTIME below is the whole list. It must equal what the Dockerfile copies, and every file is searched for keys and for
values that only the game's private maps have. BUNDLE.txt lists each file with its SHA-256."""

import argparse
import ast
import hashlib
import json
import re
import shutil
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
MAPS = ROOT / "Tools" / "MapBalance" / "CedarFour"
DOCKERFILE = "backend/stage5/deploy/Dockerfile"

MODULES = ("__init__", "choices", "contract", "display", "facts", "insights", "planner", "prompt", "providers", "quota", "rooms", "server", "sessions",
           "versions", "web")
RESOURCES = (
    "board_cedar_four_round_v5.json", "board_cedar_four_round_v3.json", "hosted_board_v3.json",
    "catalog_v2.json", "catalog_v3.json", "catalog_v4.json", "catalog_v5.json", "display_zh_Hans.json",
    "rules_v2.md", "rules_v3.md", "rules_v4.md", "input_guide_v2.md", "input_guide_v3.md", "input_guide_v4.md", "format_v2.md", "format_v3.md",
    "format_direct_recommendation_v1.md", "format_constructive_dissent_v1.md",
    "role_direct_recommendation_v1.md", "role_constructive_dissent_v1.md", "role_direct_recommendation_v2.md", "role_constructive_dissent_v2.md",
    "role_direct_recommendation_v3.md", "role_constructive_dissent_v3.md",
)
RUNTIME = (
    "backend/openai_provider.py", "backend/support.py",
    *(f"backend/stage5/{name}.py" for name in MODULES),
    *(f"backend/stage5/resources/{name}" for name in RESOURCES),
    "backend/stage5/deploy/requirements.txt", "backend/stage5/deploy/gunicorn.conf.py",
)
RECIPE = (DOCKERFILE, DOCKERFILE + ".dockerignore")

SECRET = re.compile(r"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{20,}|(?<![A-Za-z0-9])(AKIA|ASIA)[0-9A-Z]{16}(?![A-Za-z0-9])|-----BEGIN [A-Z ]*PRIVATE KEY")
PRIVATE_WORDS = re.compile(r"(?i)MapBalance|Scenario Data|observationRun|fourRoundRun|CedarBalance|rulesetId|survivorCount|\"placements?\"|\"survivors\"")


def copied(text):
    """The files that a Dockerfile copies out of its context."""
    lines = text.replace("\\\n", " ").splitlines()
    return [name for line in lines if line.startswith("COPY ") for name in line.split()[1:-1]]


def private_traces(text):
    """What must never lie beside the service: a name or a list that only the maps with their hidden values have.

    Prices are public. A list counts only when it is a map's placements, whatever stands between the numbers, or as Unity
    packs them. This is a net for accidents and not a proof."""
    found = sorted({word.lower() for word in PRIVATE_WORDS.findall(text)})
    numbers = " " + " ".join(re.findall(r"\d+", re.sub(r"[A-Za-z]\d+", " ", text))) + " "
    packed = text.lower()
    for file in ("balanced.json", "V3/preset.json", "V4Dev/preset.json", "V5Dev/preset.json"):
        people = json.loads((MAPS / file).read_text(encoding="utf-8"))["survivors"]
        if f" {' '.join(map(str, people))} " in numbers or "".join(f"{n:02x}000000" for n in people) in packed:
            found.append("the placements of " + file)
    return found


def imports(text):
    """The modules of this project that a file imports, as paths, for modules inside backend/stage5."""
    for node in ast.walk(ast.parse(text)):
        if isinstance(node, ast.ImportFrom) and node.level:
            folder = "backend/stage5/" if node.level == 1 else "backend/"
            yield from [folder + node.module.replace(".", "/") + ".py"] if node.module else [f"{folder}{name.name}.py" for name in node.names]


def problems():
    recipe = (ROOT / DOCKERFILE).read_text(encoding="utf-8")
    names = copied(recipe)
    if sorted(names) != sorted(RUNTIME):
        yield "The Dockerfile and RUNTIME differ: " + ", ".join(sorted(set(names) ^ set(RUNTIME)) or ["a file is named twice"])
    for name in (*RUNTIME, *RECIPE):
        path = ROOT / name
        if path.is_symlink() or not path.is_file():
            yield f"Missing, or a link: {name}"
            continue
        text = path.read_text(encoding="utf-8")
        if SECRET.search(text):
            yield f"{name} seems to hold a key or credential."  # never what was found
        if traces := private_traces(text):
            yield f"{name} holds private map data: {', '.join(traces)}."
        if name.startswith("backend/stage5/") and name.endswith(".py") and "/deploy/" not in name:
            for wanted in imports(text):
                if wanted not in RUNTIME:
                    yield f"{name} imports {wanted}, which is not in RUNTIME."


def main():
    ap = argparse.ArgumentParser(description="Make a self-contained Docker build context of the hosted support service.")
    ap.add_argument("--out", type=Path)
    args = ap.parse_args()
    now = datetime.now(timezone.utc)
    out = args.out or ROOT / "Builds" / f"CLSR-Support-{now:%Y%m%d-%H%M%S}"
    if out.exists():
        raise SystemExit(f"{out} already exists. Choose a new folder.")
    if wrong := list(problems()):
        raise SystemExit("Nothing was copied.\n" + "\n".join(wrong))
    lines = []
    for name in (*RUNTIME, *RECIPE):
        target = out / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / name, target)
        lines.append(f"{hashlib.sha256(target.read_bytes()).hexdigest()}  {name}")
    (out / "BUNDLE.txt").write_text(f"CLSR hosted support service, made {now:%Y-%m-%d %H:%M:%S} UTC\nBuild context: this folder\nDockerfile: {DOCKERFILE}\n\n"
                                    + "\n".join(lines) + "\n", encoding="utf-8")
    print(f"{out}: {len(lines)} files")
    return 0


if __name__ == "__main__":
    sys.exit(main())
