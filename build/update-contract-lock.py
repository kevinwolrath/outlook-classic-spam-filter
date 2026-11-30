#!/usr/bin/env python3
"""Generates acceptance/contract.lock. Run ONLY when freezing the contract; never to make failing tests pass."""
import hashlib, pathlib
root = pathlib.Path(__file__).resolve().parent.parent
files = sorted(
    [p for p in (root / "tests/SpamFilter.Tests/Acceptance").rglob("*.cs")]
    + [root / "tests/SpamFilter.Outlook.IntegrationTests/OutlookAddInTests.cs"]
    + [p for p in (root / "tests/Fixtures").rglob("*") if p.is_file()]
    + [root / "docs/ACCEPTANCE_CONTRACT.md"])
lines = ["# Frozen acceptance contract. Format: sha256(LF-normalised UTF-8)  repo-relative path"]
for p in files:
    data = p.read_text(encoding="utf-8").replace("\r\n", "\n").encode("utf-8")
    lines.append(f"{hashlib.sha256(data).hexdigest()}  {p.relative_to(root).as_posix()}")
(root / "acceptance/contract.lock").write_text("\n".join(lines) + "\n", encoding="utf-8")
print(len(lines) - 1, "files frozen")
