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
  sleep "${WAIT:-10}"
  xcrun simctl io "$phone" screenshot "$out/$name.png"
  kill -0 "$pid" || { echo "Samaat stopped on $name"; tail -40 "$out/$name.log" "$out/$name.err"; return 1; }
}

WAIT=25 open_page 01-earbuds earbuds
open_page 02-earbuds-light light
open_page 03-device device
open_page 04-device-light device-light
open_page 05-device-down device-down
open_page 06-computer-nearby nearby-computer
open_page 07-computer-code code
open_page 08-computer-paired code-paired
open_page 09-computer-paired-light code-paired-light
open_page 10-settings settings
open_page 11-settings-light settings-light
open_page 12-settings-down settings-down
open_page 13-empty empty
open_page 14-worst worst
data=$(xcrun simctl get_app_container "$phone" "$id" data)
cp "$data/Documents/self-check.txt" "$out/"
cat "$out/self-check.txt"
test "$(grep -c '^PASS ' "$out/self-check.txt")" -eq 3
! grep '^FAIL ' "$out/self-check.txt"

# A larger text size.
xcrun simctl ui "$phone" content_size accessibility-large
open_page 15-large-text-earbuds earbuds
open_page 16-large-text-device device
xcrun simctl ui "$phone" content_size large
# The app as an iPhone runs it: Apple's Bluetooth and audio instead of the simulated earbuds. It asks for Bluetooth first.
open_page 17-real-start earbuds SAMAAT_REAL=1

# The smallest screen, which has a home button and no notch.
xcrun simctl shutdown "$phone"
phone=$(xcrun simctl create small com.apple.CoreSimulator.SimDeviceType.iPhone-SE-3rd-generation)
xcrun simctl bootstatus "$phone" -b
xcrun simctl install "$phone" "$app"
WAIT=25 open_page 18-small-earbuds earbuds
open_page 19-small-device device
open_page 20-small-computer nearby-computer
open_page 21-small-settings settings
