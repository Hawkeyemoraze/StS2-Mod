import json
import re
from pathlib import Path

root = Path(__file__).resolve().parents[2]
data = json.loads((root / "lab-results/relic-audit-v110.json").read_text(encoding="utf-8"))
print(f"RELICS {len(data)}")
for relic in data:
    variables = ", ".join(f"{v['Name']}={v['BaseValue']:g}" for v in relic["DynamicVariables"])
    methods = ", ".join(re.search(r" ([A-Za-z0-9_]+)\(", m).group(1) for m in relic["Methods"] if re.search(r" ([A-Za-z0-9_]+)\(", m))
    fields = ", ".join(f"{f['Name']}={f['Value']}" for f in relic["Fields"] if f["HasSimpleValue"] and f["Value"] is not None)
    description = re.sub(r"\[/?[a-zA-Z]+\]", "", relic["Description"]).replace("\n", " ")
    print(f"{relic['Id']} | {description} | VARS {variables or '-'} | METHODS {methods or '-'} | FIELDS {fields or '-'}")
