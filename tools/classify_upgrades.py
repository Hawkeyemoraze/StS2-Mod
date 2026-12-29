"""Classify useful repeat upgrades and flag cards needing individual review."""
from pathlib import Path
import json

root = Path(__file__).resolve().parents[1]
cards = json.loads((root / "lab-results/upgrade-analysis.json").read_text(encoding="utf-8"))["cards"]
custom_missing = {"ARMAMENTS", "HIDDEN_DAGGERS", "KNIFE_TRAP", "CHARGE", "SPINNER"}
excluded_types = {"Curse", "Status", "Quest"}


def effect(snapshot):
    if snapshot is None:
        return None
    return {k: v for k, v in snapshot.items()}


def useful_delta(delta):
    return delta is not None and any((delta["energy"], delta["stars"], delta["replay"], delta["keywords"], delta["vars"]))


groups = {"excluded": [], "finite": [], "unlimited_native": [], "custom_missing": [], "second_no_effect": [], "offense_review": [], "multi_value_review": []}
for card in cards:
    cid = card["Id"]
    delta = card["Delta"]
    first, second = card.get("First"), card.get("Second")
    if card["Type"] in excluded_types or (card["UpgradeImplementation"] == "CardModel" and cid not in custom_missing) or not useful_delta(delta) and cid not in custom_missing:
        groups["excluded"].append(cid)
        continue
    if cid in custom_missing:
        groups["custom_missing"].append(cid)
        continue
    if first is not None and second == first:
        groups["second_no_effect"].append(cid)
    if delta["vars"] or delta["replay"]:
        if second == first:
            groups["finite"].append(cid)
        else:
            groups["unlimited_native"].append(cid)
    else:
        cap = 0
        if delta["keywords"]:
            cap = max(cap, 1)
        if delta["energy"] < 0:
            cap = max(cap, card["Base"]["Energy"])
        if delta["stars"] < 0:
            cap = max(cap, card["Base"]["StarCost"])
        groups["finite"].append(f"{cid}:{cap}")
    if second != first and card["Type"] == "Attack":
        offensive = {"Damage", "CalculationBase", "ExtraDamage", "CalculatedDamage"}
        if offensive & set(card["Base"]["Vars"]) and not offensive & set(delta["vars"]):
            groups["offense_review"].append(cid)
    if second != first and len(card["Base"]["Vars"]) > 1 and len(delta["vars"]) == 1:
        groups["multi_value_review"].append(cid)

(root / "lab-results/upgrade-classification.json").write_text(json.dumps(groups, indent=2), encoding="utf-8")
for name, values in groups.items():
    print(f"{name} ({len(values)}): {values}")
