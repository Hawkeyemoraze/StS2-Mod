"""Summarize live card upgrade data for the per-card balancing pass."""
from collections import Counter
from pathlib import Path
import json

root = Path(__file__).resolve().parents[1]
data = json.loads((root / "lab-results/upgrade-audit-v102.json").read_text(encoding="utf-8"))


def changed(entry):
    first = entry.get("First")
    if first is None:
        return None
    return {
        "energy": first["Energy"] - entry["Base"]["Energy"],
        "stars": first["StarCost"] - entry["Base"]["StarCost"],
        "replay": first["ReplayCount"] - entry["Base"]["ReplayCount"],
        "keywords": first["Keywords"] != entry["Base"]["Keywords"],
        "vars": {
            key: str(first["Vars"].get(key, 0) - entry["Base"]["Vars"].get(key, 0))
            for key in sorted(set(first["Vars"]) | set(entry["Base"]["Vars"]))
            if first["Vars"].get(key, 0) != entry["Base"]["Vars"].get(key, 0)
        },
    }


for entry in data:
    entry["Delta"] = changed(entry)

summary = {
    "rarity": Counter(x["Rarity"] for x in data),
    "type": Counter(x["Type"] for x in data),
    "no_native_override": [x["Id"] for x in data if x["UpgradeImplementation"] == "CardModel"],
    "no_first_upgrade_change": [x["Id"] for x in data if x["Delta"] is not None and not any((x["Delta"]["energy"], x["Delta"]["stars"], x["Delta"]["replay"], x["Delta"]["keywords"], x["Delta"]["vars"]))],
    "no_vars": [x["Id"] for x in data if not x["Base"]["Vars"]],
    "by_rarity": {},
}
for rarity in sorted({x["Rarity"] for x in data}):
    summary["by_rarity"][rarity] = [x["Id"] for x in data if x["Rarity"] == rarity]

(root / "lab-results/upgrade-analysis.json").write_text(json.dumps({"summary": summary, "cards": data}, indent=2), encoding="utf-8")
print(f"cards={len(data)}")
print("rarities:", dict(summary["rarity"]))
print("types:", dict(summary["type"]))
print("no native override:", len(summary["no_native_override"]), summary["no_native_override"])
print("no first-upgrade change:", len(summary["no_first_upgrade_change"]), summary["no_first_upgrade_change"])
print("no vars:", len(summary["no_vars"]), summary["no_vars"])
