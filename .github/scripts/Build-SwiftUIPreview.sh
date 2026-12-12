#!/usr/bin/env bash
set -euo pipefail

mode="${1:-sim}"
preview=false
case "$mode" in
  sim) rid=iossimulator-arm64; sdk=iphonesimulator; platform=iPhoneSimulator; target=arm64-apple-ios17.0-simulator; preview=true ;;
  device) rid=ios-arm64; sdk=iphoneos; platform=iPhoneOS; target=arm64-apple-ios17.0 ;;
  *) echo "Usage: $0 [sim|device]" >&2; exit 2 ;;
esac
out="$PWD/build/erapkey-swiftui/$mode"
app="$out/ErapkeySwiftUI.app"
framework="$app/Frameworks/ErapkeyBridge.framework"
bundle="com.erapchu.erapkey.swiftuipreview"
mkdir -p "$framework" "$out/core"

dotnet publish Erapkey.NativeBridge/Erapkey.NativeBridge.csproj -c Release -r "$rid" \
  -p:ErapkeyPreviewDemo="$preview" -o "$out/core"
binary="$(find "$out/core" -maxdepth 1 -type f -name '*.dylib' -print -quit)"
if [[ -z "$binary" ]]; then
  ls -la "$out/core"
  echo "No NativeAOT dylib was produced" >&2
  exit 1
fi
echo "Linking NativeAOT framework: $binary"
cp "$binary" "$framework/ErapkeyBridge"
install_name_tool -id @rpath/ErapkeyBridge.framework/ErapkeyBridge "$framework/ErapkeyBridge"
xcrun nm -gU "$framework/ErapkeyBridge" > "$out/exports.txt"
grep -i erapkey "$out/exports.txt" || true
for name in erapkey_read_vault erapkey_free; do
  grep -Eq "[[:space:]]_?${name}$" "$out/exports.txt" || { echo "Missing native export: $name" >&2; exit 1; }
done

python3 - "$app" "$framework" "$bundle" "$platform" <<'PY'
import pathlib, plistlib, sys
app, framework = map(pathlib.Path, sys.argv[1:3])
bundle, platform = sys.argv[3:]
common = dict(CFBundleInfoDictionaryVersion="6.0", CFBundleVersion="1",
              CFBundleShortVersionString="0.1.0", MinimumOSVersion="17.0",
              CFBundleSupportedPlatforms=[platform])
for path, fields in [
    (app, dict(CFBundleIdentifier=bundle, CFBundleExecutable="ErapkeySwiftUI", CFBundleName="Erapkey",
               CFBundleDisplayName="Erapkey", CFBundlePackageType="APPL", UIDeviceFamily=[1],
               UIApplicationSceneManifest=dict(UIApplicationSupportsMultipleScenes=False),
               UILaunchScreen={}, UISupportedInterfaceOrientations=["UIInterfaceOrientationPortrait"])),
    (framework, dict(CFBundleIdentifier=bundle + ".bridge", CFBundleExecutable="ErapkeyBridge",
                     CFBundleName="ErapkeyBridge", CFBundlePackageType="FMWK"))
]:
    with (path / "Info.plist").open("wb") as file:
        plistlib.dump(common | fields, file)
PY

swift_args=()
if $preview; then
  grep -Eq '[[:space:]]_?erapkey_read_demo
  swift_args=(-D PREVIEW_CAPTURE -Xcc -DERAPKEY_PREVIEW_DEMO=1)
fi

xcrun --sdk "$sdk" swiftc -parse-as-library -target "$target" \
  -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" \
  -import-objc-header Erapkey.SwiftUI/ErapkeyBridge.h \
  -F "$app/Frameworks" -framework ErapkeyBridge \
  -Xlinker -rpath -Xlinker @executable_path/Frameworks \
  "${swift_args[@]}" Erapkey.SwiftUI/ErapkeyApp.swift -o "$app/ErapkeySwiftUI"

if $preview; then
  codesign --force --sign - "$framework"
  codesign --force --sign - "$app"
  codesign --verify --deep --strict "$app"
fi
echo "App bundle: $app"
 "$out/exports.txt" || { echo 'Missing simulator fixture export' >&2; exit 1; }
  swift_args=(-D PREVIEW_CAPTURE -Xcc -DERAPKEY_PREVIEW_DEMO=1)
fi

xcrun --sdk "$sdk" swiftc -parse-as-library -target "$target" \
  -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" \
  -import-objc-header Erapkey.SwiftUI/ErapkeyBridge.h \
  -F "$app/Frameworks" -framework ErapkeyBridge \
  -Xlinker -rpath -Xlinker @executable_path/Frameworks \
  "${swift_args[@]}" Erapkey.SwiftUI/ErapkeyApp.swift -o "$app/ErapkeySwiftUI"

if $preview; then
  codesign --force --sign - "$framework"
  codesign --force --sign - "$app"
  codesign --verify --deep --strict "$app"
fi
echo "App bundle: $app"
