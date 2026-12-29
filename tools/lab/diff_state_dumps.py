"""Extract and compare the first local multiplayer state dump in two logs."""
from pathlib import Path
import difflib
import re
import sys


def extract(path: Path) -> list[str]:
    lines = path.read_text(encoding="utf-8", errors="replace").splitlines()
    start = next(i for i, line in enumerate(lines) if line.strip() == "LOCAL STATE DUMP") + 1
    result = []
    for line in lines[start:]:
        if re.match(r"^\[(?:DEBUG|INFO|WARN|ERROR|VERYDEBUG)\]", line):
            break
        result.append(line.rstrip())
    return result


host = extract(Path(sys.argv[1]))
client = extract(Path(sys.argv[2]))
for line in difflib.unified_diff(host, client, fromfile="host", tofile="client", n=3):
    print(line)
