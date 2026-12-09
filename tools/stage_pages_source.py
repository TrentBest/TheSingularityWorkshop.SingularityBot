#!/usr/bin/env python3
"""Stage the canonical SingularityBot Pages source tree for Jekyll."""
from __future__ import annotations

import argparse
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE_TREES = (
    "strategies",
    "military-plans",
    "schemas",
    "examples/bot-definitions",
    "examples/map-documents",
    "examples/match-snapshots",
)


def copy_tree(source: Path, destination: Path) -> None:
    if not source.is_dir():
        raise SystemExit(f"Required Pages source directory is missing: {source}")
    shutil.copytree(source, destination, dirs_exist_ok=True)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--destination", type=Path, default=ROOT / "_pages")
    args = parser.parse_args()

    destination = args.destination.resolve()
    if destination == ROOT or destination in ROOT.parents:
        raise SystemExit("Pages staging destination must not be the repository root or a parent of it.")
    if destination.exists():
        shutil.rmtree(destination)
    destination.mkdir(parents=True)

    copy_tree(ROOT / "docs", destination)
    for relative in SOURCE_TREES:
        copy_tree(ROOT / relative, destination / relative)

    required = (
        destination / "index.md",
        destination / "experience" / "index.html",
        destination / "experience" / "destination.json",
        destination / "forge" / "index.html",
    )
    missing = [str(path.relative_to(destination)) for path in required if not path.is_file()]
    if missing:
        raise SystemExit("Pages staging is incomplete: " + ", ".join(missing))

    print(f"Staged {len(SOURCE_TREES) + 1} source trees into {destination}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
