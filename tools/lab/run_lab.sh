#!/usr/bin/env bash
# Windows live-game test. Uses a throwaway profile and removes temporary mods on exit.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WINROOT="$(cd "$ROOT" && pwd -W)"
GAME_DIR="${STS2_GAME_DIR:-C:\\Program Files (x86)\\Steam\\steamapps\\common\\Slay the Spire 2}"
GAME_BIN="$GAME_DIR/SlayTheSpire2.exe"
MODS_DIR="$GAME_DIR/mods"
MAIN_MOD_DIR="$MODS_DIR/UnlimitedGameplay"
LAB_MOD_DIR="$MODS_DIR/UnlimitedGameplayLab"
DOTNET="$ROOT/.dotnet/dotnet.exe"
UPGRADES_ONLY=0
START_LOOP=0
MAX_LOOPS=2
SEED=ENDLESSLAB1
TIMEOUT=1800
SPEAR=50
SHIELD=75
UI_SIZE=""
SCENARIO=""
while (( $# )); do
  case "$1" in
    --upgrades-only) UPGRADES_ONLY=1; TIMEOUT=600; shift ;;
    --start-loop) START_LOOP="$2"; shift 2 ;;
    --max-loops) MAX_LOOPS="$2"; shift 2 ;;
    --seed) SEED="$2"; shift 2 ;;
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --spear) SPEAR="$2"; shift 2 ;;
    --shield) SHIELD="$2"; shift 2 ;;
    --scenario) SCENARIO="$2"; TIMEOUT=600; shift 2 ;;
    --ui) UI_SIZE="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

for dir in "$MAIN_MOD_DIR" "$LAB_MOD_DIR"; do
  if [[ -e "$dir" ]]; then
    echo "Refusing to overwrite pre-existing test mod directory: $dir" >&2
    exit 2
  fi
done
[[ -f "$GAME_BIN" ]] || { echo "Game executable not found: $GAME_BIN" >&2; exit 1; }

OUT="${ENDLESS_LAB_OUT:-$ROOT/lab-results/solo-$(date +%Y%m%d-%H%M%S)-$SEED}"
mkdir -p "$OUT/profile/AppData/Roaming/SlayTheSpire2/default/1"
OUT="$(cd "$OUT" && pwd -W)"
LAB_HOME="$OUT\\profile"
python - "$LAB_HOME\\AppData\\Roaming\\SlayTheSpire2\\default\\1\\settings.save" <<'PY'
import json, os, sys
path = sys.argv[1]
os.makedirs(os.path.dirname(path), exist_ok=True)
mods = [{"id": m, "is_enabled": True, "source": "mods_directory"} for m in ("UnlimitedGameplay", "UnlimitedGameplayLab")]
json.dump({"schema_version": 4, "fps_limit": 60, "skip_intro_logo": True, "seen_ea_disclaimer": True,
           "mod_settings": {"mods_enabled": True, "mod_list": mods}}, open(path, "w"))
PY

env 'ProgramFiles=C:\Program Files' 'ProgramFiles(x86)=C:\Program Files (x86)' 'ProgramData=C:\ProgramData' \
  DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$WINROOT/.dotnet-home" NUGET_PACKAGES="$WINROOT/.nuget/packages" \
  DOTNET_ROOT="$WINROOT/.dotnet" "$DOTNET" build "$ROOT/tools/lab/UnlimitedGameplayLab/UnlimitedGameplayLab.csproj" \
  -c Release --nologo -v q > "$OUT/build.log" 2>&1

mkdir -p "$MAIN_MOD_DIR" "$LAB_MOD_DIR"
cp "$ROOT"/dist/UnlimitedGameplay/* "$MAIN_MOD_DIR/"
cp "$ROOT/tools/lab/UnlimitedGameplayLab/bin/Release/net9.0/UnlimitedGameplayLab.dll" "$ROOT/tools/lab/UnlimitedGameplayLab/UnlimitedGameplayLab.json" "$LAB_MOD_DIR/"

pid=""
cleanup() {
  trap - EXIT INT TERM
  if [[ -n "$pid" ]] && kill -0 "$pid" 2>/dev/null; then
    kill "$pid" 2>/dev/null || true
    sleep 1
    kill -9 "$pid" 2>/dev/null || true
  fi
  if [[ -n "$pid" ]]; then wait "$pid" 2>/dev/null || true; fi
  rm -rf "$LAB_MOD_DIR" "$MAIN_MOD_DIR"
}
trap cleanup EXIT INT TERM

(
  cd "$GAME_DIR"
  HOME="$LAB_HOME" USERPROFILE="$LAB_HOME" APPDATA="$LAB_HOME\\AppData\\Roaming" LOCALAPPDATA="$LAB_HOME\\AppData\\Local" \
    ENDLESS_LAB=1 ENDLESS_LAB_SCENARIO="$SCENARIO" ENDLESS_LAB_UPGRADES_ONLY="$UPGRADES_ONLY" ENDLESS_LAB_SEED="$SEED" \
    ENDLESS_LAB_START_LOOP="$START_LOOP" ENDLESS_LAB_MAX_LOOPS="$MAX_LOOPS" ENDLESS_LAB_SPEAR="$SPEAR" ENDLESS_LAB_SHIELD="$SHIELD" \
    ENDLESS_LAB_AUTOSLAY_LOG="$OUT/autoslay.log" \
    ENDLESS_LAB_UI="${UI_SIZE:+$OUT\\ui}" ENDLESS_LAB_UI_SIZE="$UI_SIZE" \
    exec env UNLIMITED_GAMEPLAY_NO_UPDATE=1 "$GAME_BIN" $( [[ -n "$UI_SIZE" ]] && echo "--windowed --resolution $UI_SIZE" || echo "--headless" ) --force-steam=off --autoslay --log-file "$OUT/game.log" > "$OUT/stdout.log" 2>&1
) &
pid=$!
echo "Live-game output: $OUT"
elapsed=0
while kill -0 "$pid" 2>/dev/null && (( elapsed < TIMEOUT )); do
  sleep 5
  elapsed=$((elapsed + 5))
done
code=0
if kill -0 "$pid" 2>/dev/null; then
  echo "Test timed out after ${TIMEOUT}s" >&2
  code=124
else
  wait "$pid" || code=$?
fi
pid=""
echo "Game exit code: $code after ${elapsed}s"
LOG="$OUT/game.log"
[[ -s "$LOG" ]] || LOG="$OUT/stdout.log"
python - "$LOG" <<'PY'
import sys
for line in open(sys.argv[1], encoding="utf-8", errors="replace"):
    if "[UnlimitedGameplay" in line or "LAB-FAIL" in line or "divergence" in line:
        print(line.rstrip()[:600])
PY
if grep -q "LAB-DONE" "$LOG" && ! grep -q "LAB-FAIL" "$LOG" && (( code == 0 )); then
  echo "PASS"
  exit 0
fi
echo "FAIL" >&2
exit 1
