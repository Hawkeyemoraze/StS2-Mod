"""Verify the shipped ZIP layout, versions, source coverage, and release DLL."""
from pathlib import Path
import hashlib
import json
import zipfile

root = Path(__file__).resolve().parents[1]
version = json.loads((root / "assets" / "UnlimitedGameplay.json").read_text(encoding="utf-8"))["version"]
archive_path = root / "dist" / f"UnlimitedGameplay-v{version}.zip"
with zipfile.ZipFile(archive_path) as archive:
    assert archive.testzip() is None, "ZIP CRC validation failed"
    names = set(archive.namelist())
    required = {
        "UnlimitedGameplay/UnlimitedGameplay.dll",
        "UnlimitedGameplay/UnlimitedGameplay.json",
        "UnlimitedGameplay/UnlimitedGameplay.pck",
        "INSTALL.txt",
        "README.md",
        "LICENSE",
        "source/src/MapScreenFixes.cs",
        "source/src/Updating/ModUpdater.cs",
        "source/src/RelicForgeState.cs",
        "source/src/RelicForgeRules.cs",
        "source/src/RelicForgePatches.cs",
        "source/src/ForgeRestSiteOption.cs",
        "source/assets/localization/eng/events.json",
        "source/assets/localization/eng/rest_site_ui.json",
        "source/tools/lab/UnlimitedGameplayLab/MpDriver.cs",
        "source/tools/lab/check_mplab.py",
    }
    assert required <= names, f"Missing entries: {sorted(required - names)}"
    assert not any(name.endswith("UnlimitedGameplayLab.dll") for name in names)
    assert not any("/bin/" in name or "/obj/" in name for name in names)
    manifest = json.loads(archive.read("UnlimitedGameplay/UnlimitedGameplay.json"))
    assert manifest["version"] == version
    assert manifest["min_game_version"] == "0.115.0"
    pck = archive.read("UnlimitedGameplay/UnlimitedGameplay.pck")
    for i in (1, 2, 3):
        assert f"UnlimitedGameplay/audio/map_ping_{i}.wav".encode() in pck, f"map ping sound {i} missing from the PCK"
        assert f"source/assets/audio/map_ping_{i}.wav" in names
    assert b".m4a" not in pck and not any(name.endswith(".m4a") for name in names), "original recordings shipped"
    assert archive.read("UnlimitedGameplay/UnlimitedGameplay.dll") == (root / "dist" / "UnlimitedGameplay" / "UnlimitedGameplay.dll").read_bytes()
    assert b"UnlimitedGameplay.images.events.unlimited_casino.png" in archive.read("UnlimitedGameplay/UnlimitedGameplay.dll"), "casino portrait not embedded"
    assert "source/assets/images/events/unlimited_casino.png" in names
    # These are not in git, so a build from a fresh clone would silently ship without them.
    dll = archive.read("UnlimitedGameplay/UnlimitedGameplay.dll")
    for relic in ("maze", "mimic", "muzzle", "shield", "spear", "trophy"):
        assert f"UnlimitedGameplay.images.relics.{relic}.png".encode() in dll, f"{relic} relic art not embedded"
    install = archive.read("INSTALL.txt").decode("utf-8")
    assert "DO NOT put it in AppData" in install
    assert "Steam\\steamapps\\common\\Slay the Spire 2\\mods\\UnlimitedGameplay" in install

print(f"verified={archive_path}")
print(f"files={len(names)} bytes={archive_path.stat().st_size}")
print(f"sha256={hashlib.sha256(archive_path.read_bytes()).hexdigest()}")
