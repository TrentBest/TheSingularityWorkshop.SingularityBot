#!/usr/bin/env python3
"""Stamp and validate every HTML page in a built SingularityBot Pages artifact."""
from __future__ import annotations

import argparse
import json
import os
import re
from pathlib import Path

STORYBUILDER_URL = "https://trentbest.github.io/StoryBuilder/"
SIGNATURE_MARKER = 'data-sw-jazz-hands="v1"'
STYLE_ID = "singularity-jazz-hands-style"
BADGE_ID = "singularity-jazz-hands"

SIGNATURE_STYLE = """<style id="singularity-jazz-hands-style">
.sw-jazz-hands{position:fixed;right:18px;bottom:14px;z-index:2147483000;display:inline-flex;align-items:center;gap:.55rem;padding:.58rem .88rem;border:1px solid #d9b45f;border-radius:999px;background:rgba(8,13,20,.94);color:#f3d78f;text-decoration:none;box-shadow:0 8px 28px rgba(0,0,0,.34),0 0 22px rgba(217,180,95,.12);backdrop-filter:blur(12px);font:600 10px/1.1 ui-monospace,SFMono-Regular,Consolas,monospace;letter-spacing:.17em;transition:transform .25s ease,border-color .25s ease,box-shadow .25s ease}
.sw-jazz-hands:hover,.sw-jazz-hands:focus-visible{color:#fff1c8;border-color:#ffe19a;transform:translateY(-2px);box-shadow:0 10px 30px rgba(0,0,0,.4),0 0 26px rgba(217,180,95,.24)}
.sw-jazz-hands:focus-visible{outline:2px solid #ffe19a;outline-offset:4px}
.sw-jazz-hands__mark{font-size:17px;line-height:1;animation:sw-jazz-hands-wave 4.8s ease-in-out infinite}
.sw-jazz-hands__label{white-space:nowrap}
@keyframes sw-jazz-hands-wave{0%,82%,100%{transform:rotate(0) translateY(0)}86%{transform:rotate(-9deg) translateY(-2px)}90%{transform:rotate(8deg) translateY(-2px)}94%{transform:rotate(-5deg) translateY(0)}}
@media(max-width:520px){.sw-jazz-hands{right:10px;bottom:10px;padding:.5rem .7rem}.sw-jazz-hands__label{font-size:9px}}
@media(prefers-reduced-motion:reduce){.sw-jazz-hands,.sw-jazz-hands__mark{animation:none!important;transition:none!important}.sw-jazz-hands:hover,.sw-jazz-hands:focus-visible{transform:none}}
</style>"""

SIGNATURE_HTML = (
    f'<a id="{BADGE_ID}" class="sw-jazz-hands" {SIGNATURE_MARKER} href="{STORYBUILDER_URL}" '
    'aria-label="JAZZ HANDS — visit The Singularity Workshop story in StoryBuilder">'
    '<span class="sw-jazz-hands__mark" aria-hidden="true">👐</span>'
    '<span class="sw-jazz-hands__label">JAZZ HANDS</span></a>'
)


def require_manifest(manifest: object) -> dict:
    if not isinstance(manifest, dict):
        raise SystemExit("Experience destination declaration must be a JSON object.")
    required = (
        "destinationId", "repository", "purpose", "ownership", "beats",
        "proof", "interactionMode", "controls", "audio", "accessibility", "handoffs",
    )
    missing = [key for key in required if key not in manifest]
    if missing:
        raise SystemExit("Experience destination declaration is missing: " + ", ".join(missing))
    if not isinstance(manifest["beats"], list) or len(manifest["beats"]) != 5:
        raise SystemExit("Experience destination must declare exactly five ordered opening beats.")
    if not isinstance(manifest["proof"], list) or not manifest["proof"]:
        raise SystemExit("Experience destination must declare at least one evidence item.")
    return manifest


def stamp_html(path: Path, source_revision: str, run_id: str, run_attempt: str) -> None:
    content = path.read_text(encoding="utf-8")
    if not re.search(r"<html\b", content, flags=re.IGNORECASE):
        raise SystemExit(f"Not an HTML document: {path}")
    if not re.search(r"</head\s*>", content, flags=re.IGNORECASE):
        raise SystemExit(f"HTML document has no closing head element: {path}")
    if not re.search(r"</body\s*>", content, flags=re.IGNORECASE):
        raise SystemExit(f"HTML document has no closing body element: {path}")

    for name in (
        "singularitybot-source-revision",
        "singularitybot-pages-run-id",
        "singularitybot-pages-run-attempt",
    ):
        content = re.sub(
            rf'<meta\s+name=["\']{re.escape(name)}["\'][^>]*>\s*',
            "",
            content,
            flags=re.IGNORECASE,
        )

    provenance = (
        f'<meta name="singularitybot-source-revision" content="{source_revision}">\\n'
        f'<meta name="singularitybot-pages-run-id" content="{run_id}">\\n'
        f'<meta name="singularitybot-pages-run-attempt" content="{run_attempt}">\\n'
    )
    content = re.sub(
        r"</head\\s*>",
        provenance + "\\n</head>",
        content,
        count=1,
        flags=re.IGNORECASE,
    )

    marker_count = content.count(SIGNATURE_MARKER)
    style_count = content.count(f'id="{STYLE_ID}"')
    badge_count = content.count(f'id="{BADGE_ID}"')
    if style_count > 1 or badge_count > 1 or marker_count > 1:
        raise SystemExit(f"Duplicate Jazz Hands signature markers in {path}.")
    if bool(style_count) != bool(badge_count) or bool(style_count) != bool(marker_count):
        raise SystemExit(f"Partial Jazz Hands signature already exists in {path}; refusing to overwrite.")
    if marker_count == 0:
        content = re.sub(
            r"</head\\s*>",
            SIGNATURE_STYLE + "\\n</head>",
            content,
            count=1,
            flags=re.IGNORECASE,
        )
        content = re.sub(
            r"</body\\s*>",
            SIGNATURE_HTML + "\\n</body>",
            content,
            count=1,
            flags=re.IGNORECASE,
        )

    path.write_text(content, encoding="utf-8")


def validate_html(path: Path, source_revision: str, run_id: str, run_attempt: str) -> None:
    content = path.read_text(encoding="utf-8")
    if content.count(SIGNATURE_MARKER) != 1 or content.count(f'id="{BADGE_ID}"') != 1:
        raise SystemExit(f"Jazz Hands signature missing or duplicated in {path}.")
    if content.count(f'id="{STYLE_ID}"') != 1:
        raise SystemExit(f"Jazz Hands style missing or duplicated in {path}.")
    if STORYBUILDER_URL not in content or "JAZZ HANDS" not in content:
        raise SystemExit(f"Jazz Hands signature is not visibly linked to StoryBuilder in {path}.")
    if STYLE_ID not in content or "prefers-reduced-motion:reduce" not in content:
        raise SystemExit(f"Jazz Hands reduced-motion styling is missing in {path}.")
    expected = {
        "singularitybot-source-revision": source_revision,
        "singularitybot-pages-run-id": run_id,
        "singularitybot-pages-run-attempt": run_attempt,
    }
    for name, value in expected.items():
        match = re.search(
            rf'<meta\s+name=["\']{re.escape(name)}["\']\s+content=["\']([^"\']+)["\']',
            content,
            flags=re.IGNORECASE,
        )
        if match is None or match.group(1) != value:
            raise SystemExit(f"Incorrect or missing {name} provenance in {path}.")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--site", type=Path, required=True)
    parser.add_argument("--source-revision", default=os.getenv("GITHUB_SHA", ""))
    parser.add_argument("--run-id", default=os.getenv("GITHUB_RUN_ID", "local-preview"))
    parser.add_argument("--run-attempt", default=os.getenv("GITHUB_RUN_ATTEMPT", "1"))
    args = parser.parse_args()

    site = args.site.resolve()
    source_revision = args.source_revision.strip().lower()
    run_id = str(args.run_id).strip()
    run_attempt = str(args.run_attempt).strip()
    if not re.fullmatch(r"[0-9a-f]{40}", source_revision):
        raise SystemExit("--source-revision must be a full 40-character Git commit SHA.")
    if not run_id or not run_attempt:
        raise SystemExit("Pages run ID and attempt must be non-empty.")
    if not site.is_dir():
        raise SystemExit(f"Pages site directory does not exist: {site}")

    declaration_path = site / "experience" / "destination.json"
    if not declaration_path.is_file():
        raise SystemExit("Built Pages artifact is missing experience/destination.json.")
    try:
        declaration = require_manifest(json.loads(declaration_path.read_text(encoding="utf-8")))
    except json.JSONDecodeError as error:
        raise SystemExit(f"Invalid experience destination JSON: {error}") from error

    declaration["sourceRevision"] = source_revision
    declaration["pagesBuild"] = {"runId": run_id, "runAttempt": run_attempt}
    declaration_path.write_text(
        json.dumps(declaration, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )

    html_files = sorted(site.rglob("*.html"))
    if not html_files:
        raise SystemExit("No HTML pages were produced by the Pages build.")
    for path in html_files:
        stamp_html(path, source_revision, run_id, run_attempt)
    for path in html_files:
        validate_html(path, source_revision, run_id, run_attempt)

    if not (site / "experience" / "index.html").is_file():
        raise SystemExit("Built Pages artifact is missing the Operations Cockpit route.")
    print(
        f"Stamped and validated {len(html_files)} HTML page(s); "
        f"source={source_revision}; Pages run={run_id}/{run_attempt}."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
