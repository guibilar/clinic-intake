#!/usr/bin/env python3
"""Checks the documentation: relative links, JSON examples, and that the requirements and the roadmap agree."""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ID = r"[A-Z]+-\d+"
problems = []

for page in [ROOT / "README.md", ROOT / "contracts/README.md", *sorted((ROOT / "docs").glob("*.md"))]:
    text = page.read_text()
    for link in re.findall(r"\]\(([^)#\s]+)", text):
        if "://" not in link and not (page.parent / link).exists():
            problems.append(f"{page.name}: broken link {link}")
    for block in re.findall(r"```json\n(.*?)```", text, re.S):
        try:
            json.loads(block)
        except ValueError as error:
            problems.append(f"{page.name}: invalid JSON example: {error}")

requirements = (ROOT / "docs/02-requirements.md").read_text()
required = dict(re.findall(rf"^\| ({ID}) \|.*\| (\d+) \|$", requirements, re.M))

planned = {}
roadmap = (ROOT / "docs/10-roadmap.md").read_text()
for phase, body in re.findall(r"^## Phase (\d+)[^\n]*\n(.*?)(?=^## |\Z)", roadmap, re.S | re.M):
    line = re.search(r"^Requirements: (.*)$", body, re.M)
    for item in line[1].split(", ") if line else []:
        first, _, last = item.partition(" to ")
        prefix, start = first.split("-")
        end = (last or first).split("-")[1]
        for number in range(int(start), int(end) + 1):
            planned[f"{prefix}-{number}"] = phase

for key in sorted(required.keys() | planned.keys()):
    if required.get(key) != planned.get(key):
        problems.append(f"{key}: phase {required.get(key)} in requirements, {planned.get(key)} in roadmap")

print("\n".join(problems) or f"{len(required)} requirements, no problems")
sys.exit(bool(problems))
