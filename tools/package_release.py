"""Build a clean release ZIP containing only the mod, documentation, and source."""
from pathlib import Path
import hashlib
import json
import zipfile

root = Path(__file__).resolve().parents[1]
mod_dir = root / "dist" / "UnlimitedGameplay"
required = ["UnlimitedGameplay.dll", "UnlimitedGameplay.json", "UnlimitedGameplay.pck"]
for name in required:
    path = mod_dir / name
    if not path.is_file() or path.stat().st_size == 0:
        raise SystemExit(f"Missing release file: {path}")

version = json.loads((mod_dir / "UnlimitedGameplay.json").read_text(encoding="utf-8"))["version"]
output = root / "dist" / f"UnlimitedGameplay-v{version}.zip"
with zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
    for name in required:
        archive.write(mod_dir / name, f"UnlimitedGameplay/{name}")
    for name in ("INSTALL.txt", "README.md", "LICENSE"):
        archive.write(root / name, name)
    for folder in ("src", "assets"):
        for path in sorted((root / folder).rglob("*")):
            if path.is_file() and path.suffix.lower() != ".m4a" and not any(part in {"bin", "obj"} for part in path.parts):
                archive.write(path, "source/" + path.relative_to(root).as_posix())
    for name in ("pack_mod.gd", "project.godot"):
        archive.write(root / "tools" / name, f"source/tools/{name}")
    lab = root / "tools" / "lab" / "UnlimitedGameplayLab"
    for path in sorted(lab.iterdir()):
        if path.is_file() and path.suffix in {".cs", ".csproj", ".json"}:
            archive.write(path, "source/tools/lab/UnlimitedGameplayLab/" + path.name)
    for name in ("check_mplab.py", "run_lab.sh", "run_mplab.sh"):
        archive.write(root / "tools" / "lab" / name, f"source/tools/lab/{name}")

with zipfile.ZipFile(output) as archive:
    if archive.testzip() is not None:
        raise SystemExit("ZIP integrity check failed")
    names = archive.namelist()
    if any("UnlimitedGameplayLab.dll" in name for name in names):
        raise SystemExit("Test assembly accidentally included")

print(output)
print(f"files={len(names)} bytes={output.stat().st_size}")
print(f"sha256={hashlib.sha256(output.read_bytes()).hexdigest()}")
