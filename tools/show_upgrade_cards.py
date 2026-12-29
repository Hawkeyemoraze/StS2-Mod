"""Print compact live audit records for selected card IDs or upgrade categories."""
from pathlib import Path
import json
import sys

root = Path(__file__).resolve().parents[1]
data = json.loads((root / "lab-results/upgrade-analysis.json").read_text(encoding="utf-8"))["cards"]
args = set(sys.argv[1:])
for card in data:
    selected = card["Id"] in args
    if "NO_NATIVE_WITH_VARS" in args:
        selected = card["UpgradeImplementation"] == "CardModel" and bool(card["Base"]["Vars"])
    if "NATIVE_WITH_VARS" in args:
        selected = card["UpgradeImplementation"] != "CardModel" and bool(card["Base"]["Vars"])
    if "SECOND_NO_EFFECT_WITH_VARS" in args:
        selected = bool(card["Base"]["Vars"]) and card.get("First") is not None and card.get("Second") == card.get("First")
    if "COST_ONLY_WITH_VARS" in args:
        delta = card["Delta"]
        selected = bool(card["Base"]["Vars"]) and delta is not None and not delta["vars"] and not delta["replay"] and card.get("Second") != card.get("First")
    if not selected:
        continue
    print(f'\n{card["Id"]} | {card["Type"]}/{card["Rarity"]} | {card["UpgradeImplementation"]}')
    print(card["Description"].replace("\n", " "))
    print("base:", card["Base"])
    print("delta:", card["Delta"])
    if card.get("Second"):
        print("second:", card["Second"])
