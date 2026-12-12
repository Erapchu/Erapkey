#!/usr/bin/env bash
set -euo pipefail

app="$(find Erapkey.iOS/bin/Debug -name 'Erapkey.iOS.app' -type d -print -quit)"
test -n "$app"
bundle="$(/usr/libexec/PlistBuddy -c 'Print CFBundleIdentifier' "$app/Info.plist")"
runtime="$(xcrun simctl list runtimes available -j | python3 -c '
import json, sys
r = [x for x in json.load(sys.stdin)["runtimes"] if x.get("isAvailable") and ".iOS-" in x["identifier"]]
print(max(r, key=lambda x: tuple(map(int, x["version"].split("."))))["identifier"])
')"
type="$(xcrun simctl list devicetypes -j | python3 -c '
import json, sys
devices = json.load(sys.stdin)["devicetypes"]
for name in ("iPhone 17 Pro", "iPhone 17", "iPhone 16 Pro", "iPhone 16"):
    match = next((d["identifier"] for d in devices if d["name"] == name), None)
    if match:
        print(match)
        break
else:
    raise SystemExit("No supported iPhone simulator type")
')"
device="$(xcrun simctl create Erapkey-Preview "$type" "$runtime")"
cleanup() {
  xcrun simctl shutdown "$device" >/dev/null 2>&1 || true
  xcrun simctl delete "$device" >/dev/null 2>&1 || true
}
trap cleanup EXIT
echo "$type / $runtime"
xcrun simctl boot "$device"
xcrun simctl bootstatus "$device" -b
xcrun simctl status_bar "$device" override --time "9:41" --dataNetwork wifi --wifiMode active --wifiBars 3 --cellularMode active --cellularBars 4 --batteryState unplugged --batteryLevel 100
xcrun simctl ui "$device" appearance light
xcrun simctl install "$device" "$app"
container="$(xcrun simctl get_app_container "$device" "$bundle" data)"
marker="$container/Documents/erapkey-preview-ready"
mkdir -p ios-preview

capture() {
  local screen="$1" name="$2" log="ios-preview/$2.log"
  xcrun simctl terminate "$device" "$bundle" 2>/dev/null || true
  rm -f "$marker"
  xcrun simctl launch --stdout="$PWD/$log" --stderr="$PWD/ios-preview/$2.err" "$device" "$bundle" "--preview-$screen"
  for ((i=0; i<90; i++)); do
    if [[ -f "$marker" && "$(cat "$marker")" == "--preview-$screen" ]]; then
      sleep 1
      xcrun simctl io "$device" screenshot "ios-preview/$name.png"
      return 0
    fi
    sleep 1
  done
  cat "$log" "ios-preview/$2.err" || true
  echo "Timed out waiting for $screen" >&2
  return 1
}
capture unlock Erapkey-iPhone-Unlock
capture list Erapkey-iPhone-Vault
xcrun simctl ui "$device" appearance dark
capture detail Erapkey-iPhone-Item-Dark
