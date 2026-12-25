#!/usr/bin/env python3
"""Depois de editar um .cs, acerta só os espaços daquele arquivo."""
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

event = json.load(sys.stdin)
path = Path((event.get("tool_input") or {}).get("file_path", ""))
if path.suffix == ".cs" and path.is_file() and ROOT in path.resolve().parents:
    relative = path.resolve().relative_to(ROOT)
    result = subprocess.run(
        ["dotnet", "format", "whitespace", ".", "--folder", "--include", str(relative)],
        cwd=ROOT, capture_output=True, text=True)
    if result.returncode:
        print(f"Não consegui formatar {relative}: {result.stderr[-300:]}", file=sys.stderr)
        sys.exit(1)
