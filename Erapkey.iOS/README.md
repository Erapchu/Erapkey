# Erapkey iPhone preview

A standalone native UIKit project in C#, referencing `Erapkey.Core` directly. No MAUI or WebView. The main Windows solution and release pipeline are unchanged.

- Import a **test** `erapkey.dat` from Files. The app copies it into its sandbox without changing the source or replacing an existing import.
- Unlock with the master password, browse the entries, inspect a login and rename an item. Use the share button to export the encrypted copy.
- The app covers the screen as the scene becomes inactive and locks on entering the background.
- This is a prototype. It does not do cloud sync, Face ID, system AutoFill or passkeys. Do not use a production vault. To import a different test vault, delete the prototype from the test device or simulator and reinstall.

## Simulator

With Xcode 27.2 and .NET 11.0.101 on an Apple Silicon Mac, from the repository root:

```sh
dotnet workload install ios --version 11.0.101.1
dotnet build Erapkey.iOS/Erapkey.iOS.csproj -c Debug -r iossimulator-arm64 -p:EnableCodeSigning=false
bash .github/scripts/Capture-iOSPreview.sh
```

The capture script starts a fresh simulator and a synthetic vault, tests that Core can create, edit, lock and reopen it (wrong passwords must fail), and captures the real UIKit screens in `ios-preview/`. The demo launch arguments only exist in Debug. The simulator build is not a signed build for physical iPhones.
