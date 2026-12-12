#!/usr/bin/env bash
set -euo pipefail

app="$(find Erapkey.iOS/bin/Debug -name 'Erapkey.iOS.app' -type d -print -quit)"
test -n "$app"
bundle="$(/usr/libexec/PlistBuddy -c 'Print CFBundleIdentifier' "$app/Info.plist")"
# Prefer a compatible Apple-provisioned device; runner images may advertise
# simulator runtimes individually that do not support every device type.
inventory="$(xcrun simctl list -j)"
device="$(printf '%s' "$inventory" | python3 -c '
import json, re, sys
data = json.load(sys.stdin)
preferred = ("iPhone 17 Pro", "iPhone 17", "iPhone 18 Pro", "iPhone 18 Pro Max", "iPhone 16 Pro", "iPhone 16")
devices = [(runtime, d) for runtime, entries in data["devices"].items() if ".iOS-" in runtime
           for d in entries if d.get("isAvailable") and d["name"].startswith("iPhone")]
def rank(item):
    runtime, device = item
    match = re.search(r"\.iOS-(\d+(?:-\d+)*)", runtime)
    version = tuple(-int(part) for part in match.group(1).split("-")) if match else (0,)
    return (version, preferred.index(device["name"]) if device["name"] in preferred else len(preferred), device["state"] != "Booted")
if devices:
    runtime, device = min(devices, key=rank)
    print("Selected {} on {}".format(device["name"], runtime), file=sys.stderr)
    print(device["udid"])
')"
created=false
if [[ -z "$device" ]]; then
  while read -r type runtime; do
    if device="$(xcrun simctl create Erapkey-Preview "$type" "$runtime")"; then
      created=true
      break
    fi
  done < <(printf '%s' "$inventory" | python3 -c '
import json, sys
data = json.load(sys.stdin)
preferred = ("iPhone 17 Pro", "iPhone 17", "iPhone 16 Pro", "iPhone 16")
runtimes = sorted((x for x in data["runtimes"] if x.get("isAvailable") and ".iOS-" in x["identifier"]),
                  key=lambda x: tuple(map(int, x["version"].split("."))), reverse=True)
types = {x["name"]: x["identifier"] for x in data["devicetypes"]}
for runtime in runtimes:
    for name in preferred:
        if name in types:
            print(types[name], runtime["identifier"])
')
fi
if [[ -z "$device" ]]; then
  xcrun simctl list
  echo "No compatible iPhone Simulator could be selected." >&2
  exit 1
fi
echo "Selected iPhone Simulator: $device"
if $created; then
  cleanup() {
    xcrun simctl shutdown "$device" >/dev/null 2>&1 || true
    xcrun simctl delete "$device" >/dev/null 2>&1 || true
  }
  trap cleanup EXIT
fi
xcrun simctl boot "$device" 2>/dev/null || true
xcrun simctl bootstatus "$device" -b
xcrun simctl ui "$device" appearance light
# Sign the arm64 simulator bundle locally; no certificate or provisioning is used.
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
xcrun simctl install "$device" "$app"
container="$(xcrun simctl get_app_container "$device" "$bundle" data)"
marker="$container/Documents/erapkey-preview-ready"
mkdir -p ios-preview

capture() {
  local screen="$1" name="$2" log="ios-preview/$2.log"
  xcrun simctl terminate "$device" "$bundle" 2>/dev/null || true
  rm -f "$marker"
  if ! xcrun simctl launch --stdout="$PWD/$log" --stderr="$PWD/ios-preview/$2.err" "$device" "$bundle" "--preview-$screen"; then
    cat "$log" "ios-preview/$2.err" 2>/dev/null || true
    xcrun simctl spawn "$device" log show --last 3m --style compact --predicate "eventMessage CONTAINS '$bundle'" | tail -65 || true
    find "$HOME/Library/Logs/DiagnosticReports" -maxdepth 1 -name 'Erapkey*.ips' -mmin -5 -exec head -c 10000 {} \; 2>/dev/null || true
    return 1
  fi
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
