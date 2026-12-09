#!/usr/bin/env python3
"""Regression tests for Pages artifact provenance and shared signature stamping."""
from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "tools" / "prepare_pages_artifact.py"
REVISION = "a" * 40


def declaration() -> dict:
    return {
        "destinationId": "test.destination",
        "repository": "TrentBest/test",
        "sourceRevision": None,
        "purpose": "Test destination",
        "ownership": {"owns": ["test"], "doesNotOwn": ["deployment"]},
        "beats": [{"id": str(index)} for index in range(5)],
        "proof": [{"claim": "test", "classification": "illustrative"}],
        "interactionMode": "domain-specific-cockpit",
        "controls": {"skip": True},
        "audio": {"enabled": False},
        "accessibility": {"reducedMotion": True},
        "handoffs": [],
    }


class PagesArtifactTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.site = Path(self.temporary.name)
        (self.site / "experience").mkdir()
        (self.site / "forge").mkdir()
        (self.site / "experience" / "destination.json").write_text(
            json.dumps(declaration()), encoding="utf-8"
        )
        (self.site / "experience" / "index.html").write_text(
            "<!doctype html><html><head><title>Deck</title></head><body><main>Deck</main></body></html>",
            encoding="utf-8",
        )
        (self.site / "forge" / "index.html").write_text(
            "<!doctype html><html><head><title>Forge</title></head><body><main>Forge</main></body></html>",
            encoding="utf-8",
        )

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def run_stamper(self) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            [
                sys.executable,
                str(SCRIPT),
                "--site",
                str(self.site),
                "--source-revision",
                REVISION,
                "--run-id",
                "4242",
                "--run-attempt",
                "2",
            ],
            check=False,
            capture_output=True,
            text=True,
        )

    def test_stamps_every_html_page_and_the_destination_manifest(self) -> None:
        result = self.run_stamper()
        self.assertEqual(0, result.returncode, result.stderr)
        for relative in ("experience/index.html", "forge/index.html"):
            content = (self.site / relative).read_text(encoding="utf-8")
            self.assertEqual(1, content.count('data-sw-jazz-hands="v1"'))
            self.assertIn("https://trentbest.github.io/StoryBuilder/", content)
            self.assertIn('id="singularity-jazz-hands"', content)
            self.assertIn("prefers-reduced-motion:reduce", content)
            self.assertIn(f'name="singularitybot-source-revision" content="{REVISION}"', content)
            self.assertIn('name="singularitybot-pages-run-id" content="4242"', content)
        manifest = json.loads((self.site / "experience" / "destination.json").read_text(encoding="utf-8"))
        self.assertEqual(REVISION, manifest["sourceRevision"])
        self.assertEqual({"runId": "4242", "runAttempt": "2"}, manifest["pagesBuild"])

    def test_stamping_is_idempotent(self) -> None:
        first = self.run_stamper()
        self.assertEqual(0, first.returncode, first.stderr)
        second = self.run_stamper()
        self.assertEqual(0, second.returncode, second.stderr)
        content = (self.site / "experience" / "index.html").read_text(encoding="utf-8")
        self.assertEqual(1, content.count('data-sw-jazz-hands="v1"'))
        self.assertEqual(1, content.count('id="singularity-jazz-hands-style"'))

    def test_rejects_manifest_without_five_beats(self) -> None:
        manifest_path = self.site / "experience" / "destination.json"
        manifest = declaration()
        manifest["beats"] = manifest["beats"][:4]
        manifest_path.write_text(json.dumps(manifest), encoding="utf-8")
        result = self.run_stamper()
        self.assertNotEqual(0, result.returncode)
        self.assertIn("exactly five", result.stderr)


if __name__ == "__main__":
    unittest.main(verbosity=2)
