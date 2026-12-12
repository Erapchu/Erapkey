# Proposal

## Why

Erapkey is a full password manager on Windows, but on an iPhone the owner has nothing beyond the planned read-only web viewer. The branch `experiment/ios-swiftui-nativeaot` showed that the real `Erapkey.Core` runs on iOS under NativeAOT (Argon2, vault encryption and reading worked in the iPhone Simulator in CI) behind a SwiftUI screen. Now that it is proven, the next step is a complete native iPhone client with the same vault, the same merge rules and the same cloud sync. Unsupported Windows-only features are left out.

## What Changes

- A new native iPhone app, `Erapkey.SwiftUI`, written in SwiftUI. It is a client of `Erapkey.Core`, compiled with NativeAOT into an embedded framework. Swift owns only the UI and the iOS system integrations. Vault format, encryption, merge, trash, groups, search, ordering, TOTP, card and SSH key logic stay in Core.
- `Erapkey.NativeBridge` grows from one stateless `erapkey_read_vault` export into a **session bridge**. Swift opens a session and unlocks it once. Then it sends JSON commands (list, get, add, edit, trash, groups, sync, backups, settings, ...) while the vault key stays in .NET memory until lock.
- The iPhone app covers what the WinUI app does, where iOS allows it:
  - Unlock with the master password, and with Face ID / Touch ID in place of Windows Hello (vault key wrapped in the Keychain).
  - Create a new vault, import a vault file, or get the vault from the cloud on first run.
  - Browse, search, sort and group entries; view and copy fields; live TOTP codes.
  - Add, edit and delete logins, cards, hosts and SSH keys; password history, groups, trash with restore.
  - Two-way sync with Yandex Disk and Google Drive, using the same merge as the desktop.
  - Auto-lock on background and on idle; a clipboard that stays local to the device and expires.
  - Settings: theme, language, idle timeout, sync accounts, backups and restore, change master password.
- Left out on iOS: SSH agent, browser extension and native messaging, Windows passkey provider, tray icon, single-instance handling, in-app updates, window layout settings.
- Small Core changes that keep it platform-neutral:
  - Split the OAuth broker into "build authorization URI" and "exchange code" steps, so iOS can run the browser part with `ASWebAuthenticationSession`. The same split already exists on the unmerged `experiment/blazor-wasm` branch.
  - Let the host set the data directory.
  - Add a Keychain-based `IUserDataProtector`.
- CI on a macOS runner builds the app and captures iPhone Simulator screenshots of the main screens as the development feedback loop, because there is no Mac in the development cycle. It also produces an `.ipa` that is attached to a GitHub Release for manual installation. Signing for a real device depends on the Apple account the owner chooses. The pipeline works unsigned first, and signing is added as an optional step.
- Out of scope, planned as a separate change: an iOS AutoFill credential provider extension and iOS passkeys.

## Capabilities

### New Capabilities

- `ios/core-bridge`: The native session bridge between the SwiftUI app and Erapkey.Core. Covers the command contract, error results, memory ownership, events, and where the vault key lives and when it is cleared.
- `ios/vault-access`: Getting into the vault on iPhone. Covers first-run choices (create, import, from cloud), unlock with the master password or biometrics, manual and automatic lock, and hiding content in the app switcher.
- `ios/vault-entries`: Working with entries on iPhone. Covers the list, search, sort and groups, details, copying, TOTP, editing of every entry type, password history, and trash.
- `ios/cloud-sync`: Connecting Yandex Disk and Google Drive accounts on iPhone, keeping their tokens in the Keychain, and running two-way sync with the desktop merge rules.
- `ios/app-settings`: iPhone settings. Covers appearance and language, idle lock, biometric unlock toggle, backups and restore, and changing the master password.
- `ios/build-distribution`: How the iPhone app is built, checked and delivered without a Mac. Covers CI build, simulator screenshots, the `.ipa` on GitHub Releases, and optional device signing.

### Modified Capabilities

None. The project has no specs yet. The Windows app's behaviour is unchanged.

## Impact

- **New code**: `Erapkey.SwiftUI/` (SwiftUI app, generated Xcode project), `Erapkey.NativeBridge/` (session bridge), CI workflow and scripts under `.github/`.
- **Erapkey.Core**: OAuth broker split into two steps; host-settable data directory; Keychain `IUserDataProtector` (or a bridge-provided one); a session facade with the unlock, sync and backup orchestration that currently lives in WinUI view models; `InternalsVisibleTo` for the bridge. Windows behaviour must not change, and `Erapkey.Core.Tests` keeps passing.
- **External setup**: iOS redirect URIs for the Yandex and Google OAuth clients; an Apple ID or a paid Apple Developer account for installing on a device.
- **CI**: a macOS runner job per push to the iOS paths, plus a release job that attaches the `.ipa`.
- **Relation to other work**: builds on `experiment/ios-swiftui-nativeaot`. It overlaps the OAuth split on `experiment/blazor-wasm`, so whichever lands first provides it.
