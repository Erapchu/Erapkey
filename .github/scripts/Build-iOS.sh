#!/usr/bin/env bash
# Builds the iPhone app on macOS (docs/ios.md). Run from the repository root.
#
#   Build-iOS.sh framework sim|device   NativeAOT Core -> Erapkey.SwiftUI/Frameworks/ErapkeyBridge.framework
#   Build-iOS.sh test                   framework for the simulator (with the test fixture), UI tests, screenshots
#   Build-iOS.sh ipa <version>          framework for the device (no fixture), unsigned Release app, Erapkey-<version>.ipa
#
# Needs the .NET 11 SDK, Xcode 26 and xcodegen. Outputs go to build/ios/.
set -euo pipefail

root="$PWD"
swift="$root/Erapkey.SwiftUI"
out="$root/build/ios"
exports=(erapkey_version erapkey_session_create erapkey_call erapkey_set_event_handler erapkey_session_destroy erapkey_free)

build_framework() {
  local mode="$1" rid fixture platform
  case "$mode" in
    sim) rid=iossimulator-arm64; fixture=true; platform=iPhoneSimulator ;;
    device) rid=ios-arm64; fixture=false; platform=iPhoneOS ;;
    *) echo "Unknown framework mode: $mode" >&2; exit 2 ;;
  esac
  local core="$out/core-$mode" framework="$swift/Frameworks/ErapkeyBridge.framework"
  rm -rf "$core" "$framework"
  mkdir -p "$core" "$framework"

  dotnet publish Erapkey.NativeBridge/Erapkey.NativeBridge.csproj -c Release -r "$rid" \
    -p:ErapkeyFixture="$fixture" -o "$core"
  local binary="$core/libErapkey.NativeBridge.dylib"
  if [[ ! -f "$binary" ]]; then
    ls -la "$core"
    echo "No NativeAOT library was produced at $binary" >&2
    exit 1
  fi
  echo "Core library: $(du -h "$binary" | cut -f1) ($rid)"
  cp "$binary" "$framework/ErapkeyBridge"
  install_name_tool -id @rpath/ErapkeyBridge.framework/ErapkeyBridge "$framework/ErapkeyBridge"

  # The C ABI is exactly the exports of ErapkeyBridge.h; the test fixture exists only in simulator builds.
  # NativeAOT puts managed code in __TEXT,__managedcode, so nm lists the exports with type S, not T: match by name.
  xcrun nm -gU "$framework/ErapkeyBridge" | awk '{ print $NF }' | { grep '^_erapkey_' || true; } | sed 's/^_//' | sort > "$out/exports-$mode.txt"
  printf '%s\n' "${exports[@]}" | sort > "$out/exports-expected.txt"
  if ! diff -u "$out/exports-expected.txt" "$out/exports-$mode.txt"; then
    echo "The exported C functions differ from ErapkeyBridge.h" >&2
    exit 1
  fi
  echo "Export check passed for $rid: $(paste -sd' ' "$out/exports-$mode.txt")"
  # The fixture command is compiled in only with -p:ErapkeyFixture=true. Literals in a NativeAOT image are not plain
  # strings, so check the IL assembly ILC compiled from: its metadata names the method in UTF-8. The simulator build
  # must contain it, which also shows that this check can find it.
  local il="Erapkey.NativeBridge/bin/Release/net11.0/$rid/Erapkey.NativeBridge.dll" has_fixture=false
  [[ -f "$il" ]] || { echo "No IL assembly at $il" >&2; exit 1; }
  if grep -q 'SeedFixtureAsync' "$il"; then has_fixture=true; fi
  if [[ "$has_fixture" != "$fixture" ]]; then
    echo "Fixture command present: $has_fixture, expected: $fixture ($rid)" >&2
    exit 1
  fi
  echo "Fixture check passed for $rid: present=$has_fixture"

  python3 - "$framework" "$platform" <<'PY'
import pathlib, plistlib, sys
framework, platform = pathlib.Path(sys.argv[1]), sys.argv[2]
with (framework / "Info.plist").open("wb") as file:
    plistlib.dump(dict(
        CFBundleIdentifier="com.erapchu.erapkey.bridge", CFBundleExecutable="ErapkeyBridge",
        CFBundleName="ErapkeyBridge", CFBundlePackageType="FMWK", CFBundleInfoDictionaryVersion="6.0",
        CFBundleVersion="1", CFBundleShortVersionString="1.0", MinimumOSVersion="17.0",
        CFBundleSupportedPlatforms=[platform]), file)
PY
}

generate_project() {
  # The app icon is the Windows icon scaled up to the one 1024-point PNG Xcode wants.
  local icon="$swift/Sources/Resources/Assets.xcassets/AppIcon.appiconset/AppIcon.png"
  if [[ ! -f "$icon" ]]; then
    sips -s format png -z 1024 1024 Erapkey.WinUI/Assets/pass-man.ico --out "$icon" >/dev/null
  fi
  (cd "$swift" && xcodegen generate --quiet)
}

pick_simulator() {
  xcrun simctl list devices available -j | python3 -c '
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
'
}

run_tests() {
  build_framework sim
  generate_project
  local device result="$out/UITests.xcresult"
  device="$(pick_simulator)"
  rm -rf "$result" "$out/screens"
  xcrun simctl boot "$device" 2>/dev/null || true
  xcrun simctl bootstatus "$device" -b
  xcrun simctl status_bar "$device" override --time "9:41" --batteryState charged --batteryLevel 100 || true
  local status=0
  xcodebuild test -project "$swift/Erapkey.xcodeproj" -scheme Erapkey -configuration Debug \
    -destination "id=$device" -resultBundlePath "$result" | tee "$out/xcodebuild-test.log" | grep -E '^(Test |\*\*|.*error:|.*: error)' || status=${PIPESTATUS[0]}
  # Screenshots attached by the UI tests, named <test>-<screen>.png.
  mkdir -p "$out/screens"
  xcrun xcresulttool export attachments --path "$result" --output-path "$out/screens" || true
  python3 - "$out/screens" <<'PY'
import json, pathlib, sys
folder = pathlib.Path(sys.argv[1])
manifest = folder / "manifest.json"
if manifest.exists():
    for test in json.loads(manifest.read_text()):
        for item in test.get("attachments", []):
            source = folder / item["exportedFileName"]
            name = item.get("suggestedHumanReadableName") or source.name
            if source.exists():
                source.rename(folder / (pathlib.Path(name).stem + source.suffix))
PY
  return "$status"
}

build_ipa() {
  local version="${1:?Usage: Build-iOS.sh ipa <version>}"
  build_framework device
  generate_project
  local derived="$out/derived" app
  rm -rf "$derived" "$out/Payload" "$out/Erapkey-$version.ipa"
  xcodebuild build -project "$swift/Erapkey.xcodeproj" -scheme Erapkey -configuration Release \
    -sdk iphoneos -destination 'generic/platform=iOS' -derivedDataPath "$derived" \
    MARKETING_VERSION="$version" CURRENT_PROJECT_VERSION="${GITHUB_RUN_NUMBER:-1}" \
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO CODE_SIGN_IDENTITY="" | tee "$out/xcodebuild-ipa.log" | grep -E '^\*\*|error:' || true
  app="$derived/Build/Products/Release-iphoneos/Erapkey.app"
  [[ -d "$app" ]] || { echo "The Release app was not built" >&2; exit 1; }
  # The vault lives in Application Support and stays out of Files: the app must not share a folder with Files.
  python3 - "$app/Info.plist" <<'PY'
import plistlib, sys
with open(sys.argv[1], "rb") as file:
    info = plistlib.load(file)
shared = [key for key in ("UIFileSharingEnabled", "LSSupportsOpeningDocumentsInPlace") if info.get(key)]
if shared:
    raise SystemExit("The app shares its files: " + ", ".join(shared))
print("Files check passed: the app shares no folder with Files")
PY
  mkdir -p "$out/Payload"
  cp -R "$app" "$out/Payload/"
  (cd "$out" && zip -qry "Erapkey-$version.ipa" Payload)
  echo "IPA: $out/Erapkey-$version.ipa ($(du -h "$out/Erapkey-$version.ipa" | cut -f1))"
}

mkdir -p "$out"
case "${1:-}" in
  framework) build_framework "${2:?Usage: Build-iOS.sh framework sim|device}" ;;
  test) run_tests ;;
  ipa) build_ipa "${2:-}" ;;
  *) echo "Usage: $0 framework sim|device | test | ipa <version>" >&2; exit 2 ;;
esac
