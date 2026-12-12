#!/usr/bin/env bash
set -euo pipefail

app="$PWD/build/erapkey-swiftui/sim/ErapkeySwiftUI.app"
bundle=com.erapchu.erapkey.swiftuipreview
device="$(xcrun simctl list devices available -j | python3 -c '
import json, sys
data = json.load(sys.stdin)["devices"]
preferred = ("iPhone 17 Pro", "iPhone 17", "iPhone 16 Pro")
phones = [(r, d) for r, rows in data.items() if ".iOS-26-" in r
          for d in rows if d.get("isAvailable") and d["name"].startswith("iPhone")]
if not phones:
    raise SystemExit("No iOS 26 iPhone simulator is available")
r, d = min(phones, key=lambda x: (not x[0].endswith("26-2"),
                                  preferred.index(x[1]["name"]) if x[1]["name"] in preferred else 3))
print("Simulator: {} / {}".format(d["name"], r), file=sys.stderr)
print(d["udid"])
')"
xcrun simctl boot "$device" 2>/dev/null || true
xcrun simctl bootstatus "$device" -b
xcrun simctl install "$device" "$app"
data="$(xcrun simctl get_app_container "$device" "$bundle" data)"
marker="$data/Documents/erapkey-preview-ready"
mkdir -p swiftui-screens
capture() {
  local mode="$1" name="$2" log="$PWD/swiftui-screens/$2"
  rm -f "$marker"
  xcrun simctl launch --terminate-running-process --stdout="$log.stdout" --stderr="$log.stderr" \
    "$device" "$bundle" "--capture-$mode"
  for ((i=0; i<75; i++)); do
    if [[ -f "$marker" && "$(cat "$marker")" == "--capture-$mode" ]]; then
      sleep 2
      xcrun simctl io "$device" screenshot "$log.png"
      return 0
    fi
    sleep 1
  done
  cat "$log.stdout" "$log.stderr" || true
  echo "Timed out waiting for $mode" >&2
  return 1
}
xcrun simctl status_bar "$device" override --time "9:41" || true
xcrun simctl ui "$device" appearance light
capture unlock Erapkey-SwiftUI-Unlock
capture list Erapkey-SwiftUI-Vault
xcrun simctl ui "$device" appearance dark
capture detail Erapkey-SwiftUI-Item-Dark
