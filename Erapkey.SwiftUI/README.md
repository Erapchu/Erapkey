# Erapkey: SwiftUI + NativeAOT preview

A read-only SwiftUI client with a small C ABI into the existing .NET Core. The bridge opens an encrypted Erapkey vault locally using Core's existing reader and returns display fields for the UI; it does not return item passwords. It does not modify the source file. Start with a synthetic vault. Editing, sync, Face ID, AutoFill and passkeys are outside this experiment.

On an Apple Silicon Mac with .NET 11 SDK and Xcode 26.3, from the repository root:

```sh
export DEVELOPER_DIR=/Applications/Xcode_26.3.app/Contents/Developer
bash .github/scripts/Build-SwiftUIPreview.sh sim
bash .github/scripts/Capture-SwiftUIPreview.sh
```

The build script compiles Core to an iOS NativeAOT library, wraps it as an embedded framework, builds the SwiftUI app with Apple's compiler, and applies local simulator signing. No .NET iOS app workload, Swift packages or CocoaPods are required. The capture script launches the actual app in an iPhone Simulator. Its simulator-only fixture encrypts and reopens six synthetic entries through Core before a screenshot is accepted.

`Build-SwiftUIPreview.sh device` selects `ios-arm64` and omits the fixture; that unsigned output is not an installable IPA. Device signing and launch are not part of this CI check.
