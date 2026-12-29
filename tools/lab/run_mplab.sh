#!/usr/bin/env bash
# Two-client Windows live-game test with isolated profiles and automatic cleanup.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WINROOT="$(cd "$ROOT" && pwd -W)"
GAME_DIR="${STS2_GAME_DIR:-C:\\Program Files (x86)\\Steam\\steamapps\\common\\Slay the Spire 2}"
GAME_BIN="$GAME_DIR/SlayTheSpire2.exe"
MODS_DIR="$GAME_DIR/mods"
MAIN_MOD_DIR="$MODS_DIR/UnlimitedGameplay"
LAB_MOD_DIR="$MODS_DIR/UnlimitedGameplayLab"
DOTNET="$ROOT/.dotnet/dotnet.exe"
TIMEOUT="${TIMEOUT:-420}"
for dir in "$MAIN_MOD_DIR" "$LAB_MOD_DIR"; do
  if [[ -e "$dir" ]]; then
    echo "Refusing to overwrite pre-existing test mod directory: $dir" >&2
    exit 2
  fi
done
OUT_POSIX="${ENDLESS_LAB_OUT:-$ROOT/lab-results/multiplayer-$(date +%Y%m%d-%H%M%S)}"
mkdir -p "$OUT_POSIX"
OUT="$(cd "$OUT_POSIX" && pwd -W)"
for spec in host:1 client:1001; do
  role="${spec%%:*}"
  id="${spec##*:}"
  LAB_HOME="$OUT\\$role-home"
  python - "$LAB_HOME\\AppData\\Roaming\\SlayTheSpire2\\default\\$id\\settings.save" <<'PY'
import json, os, sys
path = sys.argv[1]
os.makedirs(os.path.dirname(path), exist_ok=True)
mods = [{"id": m, "is_enabled": True, "source": "mods_directory"} for m in ("UnlimitedGameplay", "UnlimitedGameplayLab")]
json.dump({"schema_version": 4, "fps_limit": 60, "skip_intro_logo": True, "seen_ea_disclaimer": True,
           "mod_settings": {"mods_enabled": True, "mod_list": mods}}, open(path, "w"))
PY
  # Different pre-run settings on each peer: only the host's may take effect (see check_mplab.py).
  python - "$LAB_HOME\\AppData\\Roaming\\SlayTheSpire2\\UnlimitedGameplay\\config.json" "$role" <<'PY'
import json, os, sys
path, role = sys.argv[1], sys.argv[2]
os.makedirs(os.path.dirname(path), exist_ok=True)
if role == "host":
    cfg = {"enemy_scaling_mode": "exponential", "start_enemy_hp_percent": 150, "start_enemy_damage_percent": 120,
           "gamble_weight_destroy": 0, "gamble_weight_lose_upgrades": 0, "gamble_weight_plus2": 0, "gamble_weight_plus3": 0,
           "gamble_weight_plus4": 0, "gamble_weight_jackpot": 100, "gamble_jackpot_upgrades": 9, "forge_gold_cost": 40,
           "slot_cost": 20, "slot_spins": 4, "slots_spins_per_shop": 2,
           "elite_hp_percent": 130, "mastery_retain_level": 2, "slot_weight_grand_prize": 1.5, "casino_price_percent": 40, "casino_bad_odds_percent": 20}
else:
    cfg = {"enemy_scaling_mode": "linear", "start_enemy_hp_percent": 60, "start_enemy_damage_percent": 80,
           "gamble_enabled": False, "forge_enabled": False, "unlimited_upgrades": False, "max_upgrade_level": 2,
           "slots_enabled": False, "slot_cost": 99, "slots_spins_per_shop": 9, "slots_animation": False,
           "elite_hp_percent": 300, "mastery_retain_level": 9, "mastery_enabled": False, "slot_weight_grand_prize": 0, "casino_enabled": False, "casino_price_percent": 100}
json.dump(cfg, open(path, "w"))
PY
done

env 'ProgramFiles=C:\Program Files' 'ProgramFiles(x86)=C:\Program Files (x86)' 'ProgramData=C:\ProgramData' \
  DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$WINROOT/.dotnet-home" NUGET_PACKAGES="$WINROOT/.nuget/packages" \
  DOTNET_ROOT="$WINROOT/.dotnet" "$DOTNET" build "$ROOT/tools/lab/UnlimitedGameplayLab/UnlimitedGameplayLab.csproj" \
  -c Release --nologo -v q > "$OUT/build.log" 2>&1 || { cat "$OUT/build.log"; exit 1; }
mkdir -p "$MAIN_MOD_DIR" "$LAB_MOD_DIR"
cp "$ROOT"/dist/UnlimitedGameplay/* "$MAIN_MOD_DIR/"
cp "$ROOT/tools/lab/UnlimitedGameplayLab/bin/Release/net9.0/UnlimitedGameplayLab.dll" "$ROOT/tools/lab/UnlimitedGameplayLab/UnlimitedGameplayLab.json" "$LAB_MOD_DIR/"

host_pid=""
client_pid=""
cleanup() {
  trap - EXIT INT TERM
  for p in "$host_pid" "$client_pid"; do
    if [[ -n "$p" ]] && kill -0 "$p" 2>/dev/null; then kill "$p" 2>/dev/null || true; fi
  done
  sleep 1
  for p in "$host_pid" "$client_pid"; do
    if [[ -n "$p" ]] && kill -0 "$p" 2>/dev/null; then kill -9 "$p" 2>/dev/null || true; fi
    if [[ -n "$p" ]]; then wait "$p" 2>/dev/null || true; fi
  done
  rm -rf "$LAB_MOD_DIR" "$MAIN_MOD_DIR"
}
trap cleanup EXIT INT TERM
launch() {
  local role="$1"
  shift
  (
    cd "$GAME_DIR"
    LAB_HOME="$OUT\\$role-home"
    HOME="$LAB_HOME" USERPROFILE="$LAB_HOME" APPDATA="$LAB_HOME\\AppData\\Roaming" LOCALAPPDATA="$LAB_HOME\\AppData\\Local" \
      ENDLESS_LAB=1 ENDLESS_LAB_ROLE="$role" ENDLESS_LAB_SCENARIO="${ENDLESS_LAB_SCENARIO:-}" ENDLESS_LAB_FULL_FORGE="${ENDLESS_LAB_FULL_FORGE:-0}" ENDLESS_LAB_FULL_COMBAT="${ENDLESS_LAB_FULL_COMBAT:-0}" \
      ENDLESS_LAB_UI="$OUT\\ui" ENDLESS_LAB_UI_SIZE="${ENDLESS_LAB_UI_SIZE:-}" \
      exec "$GAME_BIN" $( [[ -n "${ENDLESS_LAB_UI_SIZE:-}" ]] && echo "--windowed --resolution $ENDLESS_LAB_UI_SIZE" || echo "--headless" ) --force-steam=off "$@" --log-file "$OUT/$role.log" > "$OUT/$role.stdout" 2>&1
  ) &
}
launch host --fastmp=host_standard
host_pid=$!
sleep 12
launch client --fastmp=join --clientId=1001
client_pid=$!
echo "Two-client output: $OUT"
elapsed=0
while (( elapsed < TIMEOUT )) && { kill -0 "$host_pid" 2>/dev/null || kill -0 "$client_pid" 2>/dev/null; }; do
  sleep 5
  elapsed=$((elapsed + 5))
done
for role in host client; do
  p="${role}_pid"
  pid="${!p}"
  if kill -0 "$pid" 2>/dev/null; then
    echo "$role timed out" >&2
  else
    wait "$pid" || true
  fi
  eval "${role}_pid=\"\""
done
echo "Clients finished or timed out after ${elapsed}s"
if [[ -n "${ENDLESS_LAB_SCENARIO:-}" ]]; then
  # A scenario checks itself; here both peers must finish it, agree on every map, and report no failure or desync.
  grep -h "\[UnlimitedGameplayLab" "$OUT/host.log" "$OUT/client.log" | cut -c1-600
  code=0
  for role in host client; do
    if ! grep -q "LAB-DONE" "$OUT/$role.log" || grep -qiE "LAB-FAIL|divergence|desync" "$OUT/$role.log"; then
      echo "FAIL: $role did not pass the $ENDLESS_LAB_SCENARIO scenario" >&2
      code=1
    fi
  done
  grep -o "SECOND-BOSS .*" "$OUT/host.log" > "$OUT/host-maps.txt" || true
  grep -o "SECOND-BOSS .*" "$OUT/client.log" > "$OUT/client-maps.txt" || true
  if ! diff "$OUT/host-maps.txt" "$OUT/client-maps.txt"; then
    echo "FAIL: the peers' maps differ" >&2
    code=1
  fi
  (( code == 0 )) && echo "MULTIPLAYER SCENARIO PASS"
  exit "$code"
fi
python "$ROOT/tools/lab/check_mplab.py" "$OUT/host.log" "$OUT/client.log"
