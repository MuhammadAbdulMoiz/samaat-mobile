#!/usr/bin/env bash
# Installs the self-checking build (SamaatSelfCheck=true) on a simulated iPhone, opens each page, keeps a picture of it,
# and fails when a check failed or the app stopped.   usage: iphone-simulator.sh <Samaat.iOS.app> <folder for the pictures>
set -euo pipefail
app=$1
out=$2
id=io.samaat.app
mkdir -p "$out"

phone=$(xcrun simctl list devices available -j | python3 -c '
import json, sys
phones = [d for r, ds in json.load(sys.stdin)["devices"].items() if "iOS" in r for d in ds if d["name"].startswith("iPhone")]
pro = [d for d in phones if d["name"].endswith("Pro")]
print((pro or phones)[-1]["udid"])')
xcrun simctl bootstatus "$phone" -b
xcrun simctl install "$phone" "$app"

# open <picture> <page, or nothing> [VARIABLE=value for the app]
open_page() {
  local name=$1 page=$2 extra=${3:-SAMAAT_NONE=1}
  xcrun simctl terminate "$phone" "$id" 2>/dev/null || true
  local pid
  pid=$(env "SIMCTL_CHILD_SAMAAT_PAGE=$page" "SIMCTL_CHILD_$extra" xcrun simctl launch \
    --stdout="$PWD/$out/$name.log" --stderr="$PWD/$out/$name.err" "$phone" "$id" | awk '{print $2}')
  sleep "${WAIT:-12}"
  xcrun simctl io "$phone" screenshot "$out/$name.png"
  kill -0 "$pid" || { echo "Samaat stopped on $name"; tail -40 "$out/$name.log" "$out/$name.err"; return 1; }
}

WAIT=25 open_page 1-earbuds earbuds
open_page 2-device device
open_page 3-computer computer
open_page 4-settings settings
# The app as an iPhone runs it: Apple's Bluetooth and audio instead of the simulated earbuds. It asks for Bluetooth first.
open_page 5-real-start earbuds SAMAAT_REAL=1
xcrun simctl ui "$phone" content_size accessibility-large
open_page 6-large-text device

data=$(xcrun simctl get_app_container "$phone" "$id" data)
cp "$data/Documents/self-check.txt" "$out/"
cat "$out/self-check.txt"
test "$(grep -c '^PASS ' "$out/self-check.txt")" -eq 3
! grep '^FAIL ' "$out/self-check.txt"
