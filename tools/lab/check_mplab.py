"""Check two live-client logs for synchronized upgrades, Forge state, loops, combat, and pings."""
from collections import defaultdict
from decimal import Decimal, InvalidOperation
import os
import re
import sys
from pathlib import Path

if len(sys.argv) != 3:
    raise SystemExit("usage: check_mplab.py HOST_LOG CLIENT_LOG")

host_path, client_path = map(Path, sys.argv[1:3])
logs = {role: path.read_text(encoding="utf-8", errors="replace") for role, path in (("host", host_path), ("client", client_path))}
FULL_FORGE = os.environ.get("ENDLESS_LAB_FULL_FORGE") == "1"
FULL_COMBAT = os.environ.get("ENDLESS_LAB_FULL_COMBAT") == "1"
UI_VALIDATION = bool(os.environ.get("ENDLESS_LAB_UI_SIZE"))
DIAGNOSTIC_RELICS = [value.strip() for value in os.environ.get("ENDLESS_LAB_FORGE_RELICS", "").split(",") if value.strip()]
failed = False
# Must match EndlessConfig.DefaultPingLines; lab configs written by run_mplab.sh have no ping_lines, so they use the defaults.
PING_LINES = {"Reid retard", "Reid Reid Reid RETARD!!!", "Click end turn you illiterate fuck", "Jorking it"}


def fail(message):
    global failed
    print(f"FAIL: {message}", file=sys.stderr)
    failed = True


for role, text in logs.items():
    print(f"-- {role}")
    for line in text.splitlines():
        if "[UnlimitedGameplay" in line:
            print(line[:900])
    if "LAB-DONE" not in text:
        fail(f"{role} did not finish")
    if (not FULL_FORGE or FULL_COMBAT) and not re.search(r"PING-VALIDATION .*passed=True", text):
        fail(f"{role} did not validate both combat ping bubbles")
    if (not FULL_FORGE or FULL_COMBAT) and not re.search(r"SYNERGY-VALIDATION passed=True", text):
        fail(f"{role} did not validate the two-client Team Synergy exchange")
    if UI_VALIDATION:
        if not re.search(r"SYNERGY-UI-CONFIG multiplayerTab=True modes=3 localControlsEnabled=True", text):
            fail(f"{role} did not validate the Multiplayer settings tab")
        if len(re.findall(r"SYNERGY-UI-COMBAT (?:expanded|collapsed)=True", text)) != 2:
            fail(f"{role} did not validate expanded and collapsed combat-panel captures")
    if FULL_FORGE:
        validation_pattern = r"FORGE-VALIDATION directSynchronizedAction=True restSiteUiTested=False mummifiedDirectCombatRule=False fullForgeTrack=True relics=53 levels=91 players=2 persistenceLoops=2 passed=True"
    elif DIAGNOSTIC_RELICS:
        expected_mummified = str("MUMMIFIED_HAND" in DIAGNOSTIC_RELICS)
        validation_pattern = rf"FORGE-VALIDATION directSynchronizedAction=True restSiteUiTested=False mummifiedDirectCombatRule={expected_mummified} fullForgeTrack=False relics={len(DIAGNOSTIC_RELICS)} levels=\d+ players=2 persistenceLoops=2 passed=True"
    else:
        validation_pattern = r"FORGE-VALIDATION directSynchronizedAction=True restSiteUiTested=False mummifiedDirectCombatRule=True fullForgeTrack=False relics=6 levels=9 players=2 persistenceLoops=2 passed=True"
    if not re.search(validation_pattern, text):
        fail(f"{role} did not validate the expected {'full' if FULL_FORGE else 'focused'} direct-action Forge track")
    if re.search(r"LAB-FAIL|FORGE-FAIL|divergence|mismatch|Desync", text, re.IGNORECASE):
        fail(f"{role} reported a synchronization or Forge error")


def extract(text, marker):
    lines = []
    needle = marker + " "
    for line in text.splitlines():
        if needle in line:
            value = line.split(needle, 1)[1].strip()
            if marker == "LOOP-STARTED":
                value = re.sub(r" room=[A-Za-z]+", "", value)
            if marker == "PING-TEXT":
                # Each peer picks its own random line; peers must agree on who pinged, and every line must be configured.
                speaker, _, ping_text = value.partition(" text=")
                if ping_text not in PING_LINES:
                    fail(f"unexpected ping text (vanilla or unconfigured): {ping_text!r}")
                value = speaker
            lines.append(value)
    return lines


# These markers are emitted after synchronized actions or state transitions and must agree exactly.
markers = [
    "RUN-SETTINGS",
    "GAMBLE-PREVIEW",
    "FORGE-COST",
    "SLOT-MP",
    "SLOT-STATE",
    "SHOP-MP",
    "SHOP-STATE",
    "GRAND-MP",
    "MASTERY-MP",
    "UPGRADE-ACTION",
    "UPGRADED-CARD",
    "LOOP-STARTED",
    "FORGE-ACTION",
    "FORGE-SNAPSHOT",
    "FORGE-PERSISTENCE",
]
if not FULL_FORGE or FULL_COMBAT:
    markers.extend(("MAXHP", "PING-TEXT", "FORGE-COMBAT-START"))
if not FULL_FORGE and (not DIAGNOSTIC_RELICS or "MUMMIFIED_HAND" in DIAGNOSTIC_RELICS):
    markers.extend(("FORGE-MUMMIFIED", "FORGE-MUMMIFIED-CLEANUP"))
for marker in markers:
    host = extract(logs["host"], marker)
    client = extract(logs["client"], marker)
    if marker in {"UPGRADED-CARD", "PING-TEXT", "FORGE-SNAPSHOT"}:
        host.sort()
        client.sort()
    if marker == "FORGE-COMBAT-START":
        # This assertion is polled while Team Synergy waits for the other peer. Frame counts may differ; states may not.
        host = list(dict.fromkeys(host))
        client = list(dict.fromkeys(client))
    if not host or not client:
        fail(f"missing {marker} evidence (host={len(host)}, client={len(client)})")
    elif host != client:
        fail(f"{marker} differs between peers")
        print(f"host={host}", file=sys.stderr)
        print(f"client={client}", file=sys.stderr)
    else:
        print(f"MATCH {marker}: {len(host)} entries")


ACTION_RE = re.compile(
    r"mode=(?P<mode>\S+) relic=(?P<relic>\S+) target=(?P<target>\d+) "
    r"player=(?P<player>\d+) level=(?P<level>\d+) cap=(?P<cap>\d+) canForge=(?P<canForge>\S+) "
    r"vars=\[(?P<vars>.*?)\] saveLevel=(?P<saveLevel>\d+) state=(?P<state>\S+) roundtrip=(?P<roundtrip>\S+)"
)
SNAPSHOT_RE = re.compile(
    r"point=(?P<point>\S+) loop=(?P<loop>\d+) relic=(?P<relic>\S+) "
    r"player=(?P<player>\d+) level=(?P<level>\d+) cap=(?P<cap>\d+) canForge=(?P<canForge>\S+) "
    r"vars=\[(?P<vars>.*?)\] saveLevel=(?P<saveLevel>\d+) state=(?P<state>\S+) roundtrip=(?P<roundtrip>\S+)"
)
MUMMIFIED_RE = re.compile(
    r"mode=(?P<mode>\S+) player=(?P<player>\d+) seed=(?P<seed>\d+) "
    r"handSize=(?P<handSize>\d+) costs=\[(?P<costs>.*?)\] freeSlots=\[(?P<freeSlots>.*?)\] "
    r"targets=(?P<targets>\d+) distinct=(?P<distinct>\S+) passed=(?P<passed>\S+)"
)
CLEANUP_RE = re.compile(r"player=(?P<player>\d+) rngRestored=(?P<rng>\S+) handRestored=(?P<hand>\S+)")
COMBAT_START_RE = re.compile(
    r"enemy=(?P<enemy>\S+) strength=(?P<strength>\d+) weak=(?P<weak>\d+) vulnerable=(?P<vulnerable>\d+) "
    r"stone=(?P<stone>\S+) marbles=(?P<marbles>\S+) redMask=(?P<redMask>\S+) passed=(?P<passed>\S+)"
)

EXPECTED_CAPS = {"HAPPY_FLOWER": 2, "POCKETWATCH": 3, "MUMMIFIED_HAND": 1}
EXPECTED_VARS = {
    ("HAPPY_FLOWER", 1): {"Turns": "2", "Energy": "1"},
    ("HAPPY_FLOWER", 2): {"Turns": "2", "Energy": "2"},
    ("POCKETWATCH", 1): {"CardThreshold": "4", "Cards": "3"},
    ("POCKETWATCH", 2): {"CardThreshold": "4", "Cards": "4"},
    ("POCKETWATCH", 3): {"CardThreshold": "5", "Cards": "5"},
    ("MUMMIFIED_HAND", 1): {},
}


def parse_vars(value):
    if not value:
        return {}
    result = {}
    for item in value.split(","):
        name, separator, number = item.partition("=")
        if not separator or name in result:
            raise ValueError(f"invalid dynamic variables: {value}")
        result[name] = number
    return result


def parse_lines(role, marker, pattern):
    parsed = []
    for line in extract(logs[role], marker):
        match = pattern.fullmatch(line)
        if not match:
            fail(f"{role} has malformed {marker} line: {line}")
            continue
        item = match.groupdict()
        for key in ("target", "player", "level", "cap", "saveLevel", "loop", "seed", "handSize", "targets", "strength", "weak", "vulnerable"):
            if key in item and item[key] is not None:
                item[key] = int(item[key])
        if "vars" in item:
            try:
                item["vars"] = parse_vars(item["vars"])
            except ValueError as ex:
                fail(f"{role}: {ex}")
        parsed.append(item)
    return parsed


for role in logs:
    actions = parse_lines(role, "FORGE-ACTION", ACTION_RE)
    grouped = defaultdict(list)
    players = set()
    for action in actions:
        relic = action["relic"]
        target = action["target"]
        grouped[relic].append(action)
        players.add(action["player"])
        if action["mode"] != "DIRECT_SYNCHRONIZED_ACTION":
            fail(f"{role} {relic} level {target} was not labeled as a direct synchronized action")
        if action["level"] != target or action["saveLevel"] != target:
            fail(f"{role} {relic} target/live/save levels disagree: {action}")
        if action["roundtrip"] != "match" or not action["state"]:
            fail(f"{role} {relic} level {target} failed its serialization round-trip")
        expected_vars = EXPECTED_VARS.get((relic, target))
        if expected_vars is not None and action["vars"] != expected_vars:
            fail(f"{role} {relic} level {target} vars={action['vars']} expected={expected_vars}")

    if len(players) != 2:
        fail(f"{role} Forge actions did not cover exactly two players: {sorted(players)}")
    if DIAGNOSTIC_RELICS and set(grouped) != set(DIAGNOSTIC_RELICS):
        fail(f"{role} diagnostic relic coverage differs: actual={sorted(grouped)} expected={sorted(DIAGNOSTIC_RELICS)}")
    for relic, cap in EXPECTED_CAPS.items():
        if DIAGNOSTIC_RELICS and relic not in DIAGNOSTIC_RELICS:
            continue
        if relic not in grouped:
            fail(f"{role} has no Forge actions for {relic}")
        elif max(action["cap"] for action in grouped[relic]) != cap:
            fail(f"{role} {relic} cap differs from expected {cap}")

    for relic, relic_actions in grouped.items():
        targets = sorted({action["target"] for action in relic_actions})
        cap = max(action["cap"] for action in relic_actions)
        if targets != list(range(1, cap + 1)):
            fail(f"{role} {relic} did not exercise every level through cap: {targets} cap={cap}")
        for target in targets:
            at_level = [action for action in relic_actions if action["target"] == target]
            if len(at_level) != 2 or {action["player"] for action in at_level} != players:
                fail(f"{role} {relic} level {target} does not have one action per player")
            for action in at_level:
                expected_can_forge = target < action["cap"]
                if action["canForge"] != str(expected_can_forge):
                    fail(f"{role} {relic} level {target} has wrong CanForge state")

    snapshots = parse_lines(role, "FORGE-SNAPSHOT", SNAPSHOT_RE)
    by_point = defaultdict(list)
    for snapshot in snapshots:
        by_point[snapshot["point"]].append(snapshot)
        if snapshot["roundtrip"] != "match" or not snapshot["state"]:
            fail(f"{role} {snapshot['point']} {snapshot['relic']} failed its serialization round-trip")
    expected_snapshot_keys = {(action["player"], action["relic"]) for action in actions}
    for point, loop in (("CAP", 0), ("LOOP1", 1), ("LOOP2", 2)):
        point_snapshots = by_point.get(point, [])
        keys = {(snapshot["player"], snapshot["relic"]) for snapshot in point_snapshots}
        if len(point_snapshots) != len(expected_snapshot_keys) or keys != expected_snapshot_keys:
            fail(f"{role} {point} snapshot coverage differs from Forge actions")
        for snapshot in point_snapshots:
            if snapshot["loop"] != loop or snapshot["level"] != snapshot["cap"] or snapshot["saveLevel"] != snapshot["cap"] or snapshot["canForge"] != "False":
                fail(f"{role} {point} has non-cap or wrong-loop state: {snapshot}")

    for key in expected_snapshot_keys:
        versions = []
        for point in ("CAP", "LOOP1", "LOOP2"):
            matches = [s for s in by_point.get(point, []) if (s["player"], s["relic"]) == key]
            if len(matches) == 1:
                snapshot = matches[0]
                versions.append((snapshot["level"], snapshot["cap"], snapshot["canForge"], snapshot["vars"], snapshot["saveLevel"]))
        if len(versions) == 3 and any(version != versions[0] for version in versions[1:]):
            fail(f"{role} Forge-owned state changed across endless loops for player/relic {key}: {versions}")

    for point in ("LOOP1", "LOOP2"):
        persistence = [line for line in extract(logs[role], "FORGE-PERSISTENCE") if line.startswith(f"point={point} ") and line.endswith("passed=True")]
        if len(persistence) != 1:
            fail(f"{role} missing successful {point} persistence assertion")

    mummified = parse_lines(role, "FORGE-MUMMIFIED", MUMMIFIED_RE)
    cleanup = parse_lines(role, "FORGE-MUMMIFIED-CLEANUP", CLEANUP_RE)
    if FULL_FORGE or (DIAGNOSTIC_RELICS and "MUMMIFIED_HAND" not in DIAGNOSTIC_RELICS):
        if mummified or cleanup:
            fail(f"{role} track unexpectedly modified the combat hand")
    else:
        if len(mummified) != 2 or {item["player"] for item in mummified} != players:
            fail(f"{role} Mummified Hand combat-rule evidence does not cover both players")
        for item in mummified:
            if item["mode"] != "DIRECT_SYNCHRONIZED_COMBAT_RULE" or item["handSize"] != 3:
                fail(f"{role} Mummified Hand test was not the controlled direct combat-rule test")
            try:
                costs = [Decimal(value) for value in item["costs"].split(",") if value != ""]
            except InvalidOperation:
                fail(f"{role} has invalid Mummified Hand costs: {item['costs']}")
                continue
            free_slots = [int(value) for value in item["freeSlots"].split(",") if value != ""]
            zero_slots = [index for index, cost in enumerate(costs) if cost == 0]
            if len(costs) != 3 or sorted(free_slots) != zero_slots or len(set(free_slots)) != 2:
                fail(f"{role} Mummified Hand did not make exactly two distinct controlled cards free: {item}")
            if item["targets"] != 2 or item["distinct"] != "True" or item["passed"] != "True":
                fail(f"{role} Mummified Hand two-target assertion failed: {item}")

        if len(cleanup) != 2 or {item["player"] for item in cleanup} != players:
            fail(f"{role} Mummified Hand cleanup evidence does not cover both players")
        for item in cleanup:
            if item["rng"] != "True" or item["hand"] != "True":
                fail(f"{role} Mummified Hand did not restore hand/RNG: {item}")

    if not FULL_FORGE or FULL_COMBAT:
        combat_start = parse_lines(role, "FORGE-COMBAT-START", COMBAT_START_RE)
        stone_required = FULL_FORGE or not DIAGNOSTIC_RELICS or "PHILOSOPHERS_STONE" in DIAGNOSTIC_RELICS
        marbles_required = FULL_FORGE or not DIAGNOSTIC_RELICS or "BAG_OF_MARBLES" in DIAGNOSTIC_RELICS
        mask_required = FULL_FORGE or not DIAGNOSTIC_RELICS or "RED_MASK" in DIAGNOSTIC_RELICS
        for item in combat_start:
            if item["passed"] != "True":
                fail(f"{role} start-of-combat relic assertion failed: {item}")
            if stone_required and (item["strength"] != 0 or item["stone"] != "True"):
                fail(f"{role} forged Philosopher's Stone left starting Strength on {item['enemy']}: {item}")
            if marbles_required and (item["weak"] < 1 or item["vulnerable"] < 1 or item["marbles"] != "True"):
                fail(f"{role} forged Bag of Marbles missed its first-turn debuffs on {item['enemy']}: {item}")
            if mask_required and (item["weak"] < 1 or item["vulnerable"] < 1 or item["redMask"] != "True"):
                fail(f"{role} forged Red Mask missed its first-turn debuffs on {item['enemy']}: {item}")

# Pre-run settings: run_mplab.sh gives the peers different configs; both must use the host's snapshot.
HOST_SETTINGS = ("gamble=on[0/0/0/0/0/100 jackpot+9] forge=on cost=40 upgrades=unlimited cap=0 "
                 "scaling=Exponential startHp=150% startDmg=120% elite=130% boss=100% slots=on[5/10/5/12/8/10/10/5/15/8/5/7 cost=20 spins=4 shop=2 grand=1.5] "
                 "mastery=on[cost 5/10/20 retain 2 ethereal 4 innate 7 exhaust 8 bonus 5/15] "
                 "casino=on[chance 30% price 40% spins 5 gambles 2 bad 20%]")
for role, text in logs.items():
    settings = extract(text, "RUN-SETTINGS")
    if not settings or any(value != f"snapshot=True {HOST_SETTINGS}" for value in settings):
        fail(f"{role} does not use the host's settings snapshot: {settings}")
    local = extract(text, "LOCAL-CONFIG")
    if role == "client" and (not local or "startHp=60%" not in local[0]):
        fail(f"client's own config was not the different one the lab wrote: {local}")
    previews = extract(text, "GAMBLE-PREVIEW")
    if len(previews) != 2 or any("outcome=Jackpot upgrades=9 offered=True" not in value for value in previews):
        fail(f"{role} Gamble preview does not follow the host's weights: {previews}")
    costs = extract(text, "FORGE-COST")
    if len(costs) != 2 or any("offered=True cost=40" not in value or "cardCap=2147483647" not in value for value in costs):
        fail(f"{role} Forge cost or card cap does not follow the host's settings: {costs}")
    fight = [line for line in text.splitlines() if "ENEMIES fight start loop=1 " in line]
    if not fight or "hpx=2.625" not in fight[0]:
        fail(f"{role} loop-1 enemy HP multiplier is not 1.5 x 1.75 = 2.625 (exponential, 150% start): {fight[:1]}")
    for neow in extract(text, "NEOW-OPTIONS"):
        options = re.search(r"options=\[(.*)\]", neow)
        if ".EVENT.description" in neow or not options or len([o for o in options.group(1).split(",") if o]) < 2:
            fail(f"{role} Neow treated the settings snapshot as custom-run modifiers: {neow}")
    spins = extract(text, "SLOT-MP")
    states = extract(text, "SLOT-STATE")
    if len(spins) != 10 or len(states) != 2 or any("refused" not in s for s in spins if "spin=5/4" in s) \
            or any("used=False" not in s for s in spins):
        fail(f"{role} slot spins (4 per player at the host's cost, a 5th refused, rest action unused) are wrong: {spins} {states}")
    print(f"SLOTS {role}: " + "; ".join(spins))
    grand = extract(text, "GRAND-MP")
    if len(grand) != 4 or any("ok=True" not in g or "tents=1" not in g for g in grand) \
            or any("already own" not in g for g in grand if "spin=2 " in g):
        # A player may already own the tent from an earlier natural spin; the second forced prize is always gold.
        fail(f"{role} grand prize (tent once, then gold) is wrong: {grand}")
    mastery = extract(text, "MASTERY-MP")
    if not mastery or any(int(re.search(r"\+(\d+) cost=", m).group(1)) < 12 for m in mastery):
        fail(f"{role} mastery cards missing or below +12: {mastery}")
    print(f"MASTERY {role}: " + "; ".join(mastery))
    map_ping = extract(text, "MAPPING-MP")
    if len(map_ping) != 1 or not re.match(r"plays=1 sounds=3$", map_ping[0]):
        fail(f"{role} map ping did not play exactly one voice line: {map_ping}")
    print(f"MAP PING {role}: " + "; ".join(map_ping))
    casino_steps = extract(text, "CASINO-STEP")
    casino = extract(text, "CASINO-MP")
    if [c.split()[0] for c in casino_steps] != ["SLOTS", "SLOTS", "GAMBLE", "LEAVE"] or "finished=True" not in casino_steps[-1] \
            or "spins=2 gambles=1" not in casino_steps[-1] or len(casino) != 1 or "cost=8 " not in casino[0]:
        fail(f"{role} casino (2 spins, 1 gamble at 8 gold, leave) went wrong: {casino_steps} {casino}")
    print(f"CASINO {role}: " + "; ".join(casino_steps + casino))
    shop = extract(text, "SHOP-MP")
    shop_states = extract(text, "SHOP-STATE")
    if len(shop) != 6 or len(shop_states) != 2 or any("ok=False" not in s for s in shop if "spin=3/2" in s) \
            or any("ok=True" not in s for s in shop if "spin=3/2" not in s):
        fail(f"{role} shop slot spins (2 per player at the host's cost, a 3rd refused) are wrong: {shop} {shop_states}")
    print(f"SHOP {role}: " + "; ".join(shop))
    print(f"SETTINGS {role}: snapshot ok, neow checks={len(extract(text, 'NEOW-OPTIONS'))}")

# Both peers run every player's casino choices: the result lines must match exactly (4 spins, 2 gambles).
casino_lines = {role: [m.group(1) for m in re.finditer(r"\] (Casino (?:spin|gamble) .*)$", text, re.M)] for role, text in logs.items()}
# (Each peer logs its own choices as it makes them, so the order between players may differ.)
if len(casino_lines.get("host", [])) != 6 or sorted(casino_lines.get("host", [])) != sorted(casino_lines.get("client", [])):
    fail(f"casino results differ between peers or are missing: {casino_lines}")
else:
    print("CASINO results match: " + " | ".join(casino_lines["host"]))

# Team Synergy: each receiver must get the sender's exact display fingerprint, then retain an Off tombstone
# when the sender deliberately retransmits an older revision and a packet from an earlier combat.
if not FULL_FORGE or FULL_COMBAT:
    local_re = re.compile(r"mode=(TeamCards|FullHand) fingerprint=([0-9A-F]{64}) entries=(\d+)")
    remote_re = re.compile(r"owner=(\d+) mode=(TeamCards|FullHand) revision=(\d+) fingerprint=([0-9A-F]{64}) entries=(\d+)")
    synergy = {}
    for role, text in logs.items():
        defaults = extract(text, "SYNERGY-DEFAULT")
        cleared = extract(text, "SYNERGY-CLEARED")
        if defaults != ["mode=Off remoteCount=0"]:
            fail(f"{role} did not begin with private, empty Team Synergy state: {defaults}")
        if cleared != ["remoteCount=0 staleRejected=True oldCombatRejected=True"]:
            fail(f"{role} did not reject stale/old-combat packets after Off: {cleared}")
        local_lines, remote_lines = extract(text, "SYNERGY-LOCAL"), extract(text, "SYNERGY-REMOTE")
        if len(local_lines) != 1 or len(remote_lines) != 1:
            fail(f"{role} has incomplete Team Synergy exchange evidence")
            continue
        local, remote = local_re.fullmatch(local_lines[0]), remote_re.fullmatch(remote_lines[0])
        if not local or not remote:
            fail(f"{role} has malformed Team Synergy exchange evidence")
            continue
        expected_local = "TeamCards" if role == "host" else "FullHand"
        expected_remote = "FullHand" if role == "host" else "TeamCards"
        if local.group(1) != expected_local or remote.group(2) != expected_remote:
            fail(f"{role} Team Synergy modes differ from the local privacy choices")
        if int(local.group(3)) <= 0 or int(remote.group(5)) <= 0 or int(remote.group(3)) <= 0:
            fail(f"{role} Team Synergy exchange has no cards or an invalid revision")
        synergy[role] = (local, remote)
    if len(synergy) == 2:
        for sender, receiver in (("host", "client"), ("client", "host")):
            sent, received = synergy[sender][0], synergy[receiver][1]
            if sent.group(1) != received.group(2) or sent.group(2) != received.group(4) or sent.group(3) != received.group(5):
                fail(f"{sender}'s published Team Synergy fingerprint differs from {receiver}'s received snapshot")
            else:
                print(f"MATCH SYNERGY-{sender.upper()} revision={received.group(3)} entries={received.group(5)} fingerprint={received.group(4)}")

if failed:
    print("MULTIPLAYER FAIL")
    sys.exit(1)
print("MULTIPLAYER PASS")
