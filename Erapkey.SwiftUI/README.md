# Erapkey for iPhone

A SwiftUI app on top of Erapkey Core, which runs inside it as a NativeAOT library (`Erapkey.NativeBridge`). See [docs/ios.md](../docs/ios.md) for the architecture, the bridge contract, building and testing.

On a Mac with the .NET 11 SDK, Xcode 26 and XcodeGen (`brew install xcodegen`), from the repository root:

```sh
bash .github/scripts/Build-iOS.sh test             # simulator: UI tests and screenshots in build/ios/screens
bash .github/scripts/Build-iOS.sh ipa 0.0.0-local  # device: unsigned build/ios/Erapkey-0.0.0-local.ipa
```

After the first run, `Erapkey.xcodeproj` can be opened in Xcode. It is generated from `project.yml` and not committed.
