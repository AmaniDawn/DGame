#!/usr/bin/env python3
"""Launch the project-local Unity CLI MCP server relative to this checkout."""

from pathlib import Path
import subprocess
import sys


REPO = Path(__file__).resolve().parents[4]


def main() -> int:
    unity_cli = REPO / "GameUnity/Tools/unity.exe"
    project_path = REPO / "GameUnity"
    if not unity_cli.is_file():
        print(f"Missing Unity CLI: {unity_cli}", file=sys.stderr)
        return 2
    return subprocess.call(
        [str(unity_cli), "mcp", "--project-path", str(project_path), *sys.argv[1:]],
        cwd=REPO,
    )


if __name__ == "__main__":
    sys.exit(main())
