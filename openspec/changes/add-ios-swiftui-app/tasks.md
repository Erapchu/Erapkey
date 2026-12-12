# Tasks

## 1. Project base and CI build

- [x] 1.1 Create a feature branch from `develop`, merge `experiment/ios-swiftui-nativeaot` into it, and verify the existing preview workflow still produces its three screenshots on that branch
- [x] 1.2 Add `Erapkey.SwiftUI/project.yml` (XcodeGen). It declares an iPhone-only, portrait app target (iOS 17), a UI test target, Info.plist keys (`NSFaceIDUsageDescription`, `NSCameraUsageDescription`, URL types), an asset catalog, and `ErapkeyBridge.framework` as an embedded prebuilt dependency. Verify `xcodegen` plus `xcodebuild build` succeeds for the simulator in CI.
- [x] 1.3 Turn `Build-SwiftUIPreview.sh` into the pre-build step that publishes `Erapkey.NativeBridge` for `iossimulator-arm64` or `ios-arm64` and wraps it as a framework. Verify the CI log shows the export check passing for both RIDs.
- [ ] 1.4 Replace `ios-swiftui-preview.yml` with `ios.yml`: macOS runner, triggered on pushes touching `Erapkey.SwiftUI/**`, `Erapkey.NativeBridge/**`, `Erapkey.Core/**` or the workflow itself, plus manual dispatch. It builds, runs UI tests and uploads screenshots and `.xcresult`. Verify a push that touches only `Erapkey.Core` starts the job.

## 2. Core platform seams (Windows unchanged)

- [x] 2.1 Add `Constants.ConfigureDataDirectory(path)`, which must be called before first path use and throws if paths were already computed. Verify with new tests in `Erapkey.Core.Tests`, and check that a Windows Debug run still uses `%LOCALAPPDATA%\Erapkey.Dev`.
- [x] 2.2 Add `KeyedUserDataProtector : IUserDataProtector` (AES-GCM with a host-supplied 32-byte key) and let token holders take any `IUserDataProtector`. Verify round-trip and tamper tests, and that wrong-key decryption throws `CryptographicException`.
- [x] 2.3 Bring the OAuth split from `experiment/blazor-wasm` into `OAuthProvider` (`BuildAuthorizationUri`, `ExchangeCodeAsync`), the configurable Yandex `DeviceId`/`DeviceName`, and a Google mode without a client secret for an iOS client. Verify existing OAuth tests pass, new tests cover `state` mismatch and PKCE parameters, and the Windows connect flow still works in a manual Debug run.
- [x] 2.4 Move the 14-day `MasterPasswordInterval` into Core and reference it from `Erapkey.Windows`. Verify the solution builds and the Windows Hello tests (if any) still pass.
- [ ] 2.5 Check that the Yandex OAuth app accepts a custom-scheme redirect such as `erapkey://oauth/yandex`. Record the chosen redirect for Yandex and Google in design.md under Decision 10, and verify by completing an authorization in a browser that ends at the custom-scheme URL.

## 3. Session facade and bridge contract

- [x] 3.1 Add `Erapkey.Core/Sessions/VaultSession`, which owns one unlock: create, import, unlock with password, lock (cancels transfers, zeroes the key), state, purge expired trash and daily backup after unlock. Verify with unit tests on temporary vault folders.
- [x] 3.2 In `Erapkey.NativeBridge`, implement the command dispatcher, the request/response/error DTOs with a source-generated JSON context, and stable error codes (`locked`, `wrong_password`, `unsupported_vault_version`, `not_found`, `conflict`, `network`, `cancelled`, `needs_cloud_password`, `internal`). Verify contract tests for each error path.
- [x] 3.3 Export the C ABI (`erapkey_version`, `erapkey_session_create`, `erapkey_call`, `erapkey_set_event_handler`, `erapkey_session_destroy`, `erapkey_free`) and update `ErapkeyBridge.h`. Each export catches every exception. Verify the CI export check lists exactly these symbols in release builds.
- [ ] 3.4 Create `Erapkey.NativeBridge.Tests` that drives the dispatcher in-process. Add it to the solution and to `check-pull-requests.yml`. Verify it runs and passes on the Windows PR check.
- [x] 3.5 Add the Swift `CoreClient` actor: calls run in `Task.detached`, results decode into `Codable` types, and buffers are freed. Add the event callback that hops to the main actor, and the contract version check at startup with an error screen. Verify with a UI test that starts the app and reaches the first-run screen.
- [x] 3.6 Add the `DEBUG`-only fixture command that creates a synthetic vault through Core, enabled by a launch environment variable. Verify the release-build export and symbol check shows no fixture entry point.
- [x] 3.7 Write `docs/ios.md` (with `docs/ru/ios.md`) describing the architecture and bridge contract: commands, errors, memory ownership, events. Verify every command implemented so far is listed.

## 4. Read-only milestone: unlock, browse, copy (first device install)

- [x] 4.1 Build the first-run screen: create vault (password and confirmation) and import from Files (copied into the container only after a successful unlock). Verify with UI tests for create, import and a wrong password, and check that the imported file is not visible in Files.
- [x] 4.2 Build the unlock screen with the master password, the newer-format message and an empty field after each attempt. Verify with UI tests for correct and wrong passwords, plus a contract test for an unsupported version.
- [x] 4.3 Implement `entries.list` (display fields only, no secrets), search, sort/order (persisted), and group sections in a SwiftUI `List`. Verify a contract test asserting no secret fields in list results, and a UI test for search and sort persistence across relaunch.
- [x] 4.4 Add entry details for login, card, host and SSH key, with hidden secrets revealed per field through `entries.reveal` and an expired-card mark. Verify with UI tests and screenshots of each type in light and dark.
- [x] 4.5 Add copying through `UIPasteboard`: local-only, 30-second expiry, with a confirmation toast. Verify a UI test copies a field and reads the pasteboard, and a unit test checks the options passed.
- [x] 4.6 Add live TOTP codes with the remaining time and copy. Verify a contract test for `totp.code` against a known secret and time, and a UI test that sees the code change at the period boundary.
- [x] 4.7 Add locking: Lock button, lock on background with a privacy cover, idle lock from the last touch. Verify with UI tests: background and foreground shows the unlock screen; idle lock with a short timeout (the Debug launch variable `ERAPKEY_IDLE_SECONDS` stands in for the fixture settings, since the setting is in minutes).
- [x] 4.8 Install the release-configuration `ios-arm64` build on the owner's iPhone (re-signed with an Apple ID), import a real vault copy, and browse it. Verify that NativeAOT Core runs on the device and that unlock time is acceptable. Record the result in `docs/ios.md`.

## 5. Editing, groups and trash

- [x] 5.1 Implement `entries.save` as a patch onto the stored `Credential` in `VaultSession` (create and edit, password history, modification time, unshown fields kept). Verify contract tests that include an entry with extra fields surviving an edit.
- [ ] 5.2 Build the edit sheets for login, card (formatting, brand, checksum warning), host (linked SSH key) and SSH key (paste, generate Ed25519, copy public key). Verify UI tests for creating and editing each type, with screenshots.
- [ ] 5.3 Add password history display with reveal and copy. Verify a UI test after two password changes.
- [ ] 5.4 Add TOTP setup: camera scan (VisionKit), image from Photos (Vision), and a pasted link or secret, all parsed by `totp.parseLink`. Verify a contract test for link parsing and non-otpauth rejection, and a UI test for the paste path. Check the camera path on the device.
- [ ] 5.5 Add groups: create, rename, delete (entries become ungrouped), and move entries. Verify contract and UI tests.
- [ ] 5.6 Add trash: list, restore into the previous group if it exists, permanent delete with confirmation, and purge by the desktop retention. Verify contract tests for restore and purge, and a UI test for a restore flow.

## 6. Biometric unlock

- [ ] 6.1 Add `biometric.dat` handling to `VaultSession`: wrap the vault key and the last master-password time with a host-supplied key (AES-GCM), unlock with it, and enforce the 14-day interval. Verify contract tests for success, expired interval, a wrong key and a tampered file.
- [ ] 6.2 In Swift, create the wrap key in a Keychain item with `.biometryCurrentSet`, read it with Face ID/Touch ID at unlock, and fall back to the password on cancel or failure. Verify a UI test with simulator biometric enrollment and match where the runner allows it; otherwise verify manually on the device, including a re-enrollment invalidating it.
- [ ] 6.3 Add the Security settings toggle (enable after the master password, disable deletes the Keychain item and `biometric.dat`, unavailable without enrollment). Verify UI tests for the toggle states, and on the device check that the next launch offers Face ID.

## 7. Cloud sync

- [ ] 7.1 Generate `Config.json` with OAuth client IDs from CI secrets into the app bundle, and show "not configured" without them. Verify a CI build without secrets succeeds and its screenshot shows the message.
- [ ] 7.2 Implement `cloud.beginConnect` and `cloud.completeConnect` in the bridge (state and verifier kept in the session), the device-key Keychain item passed at session creation, and token storage through `KeyedUserDataProtector`. Verify contract tests with a stub token endpoint for success, state mismatch and cancel.
- [ ] 7.3 In Swift, run `ASWebAuthenticationSession` with the registered callback schemes, show the account name and disconnect. Verify on the device by connecting and disconnecting Yandex Disk and Google Drive, and that disconnect survives a restart.
- [ ] 7.4 Implement `cloud.sync` over `SyncService`, with stage events, `needs_cloud_password` and retry with `cloudPassword`, and the last sync time. Verify contract tests with a fake `ICloudService`: merge summary, cloud password flow, cancel on lock, and the concurrent-upload retry.
- [ ] 7.5 Add contract tests for a phone-plus-two-desktops sequence (edits, trash and group changes on three copies merged in different orders). Verify all copies converge to the same vault.
- [ ] 7.6 Add pull-to-refresh and Settings sync with progress, one sync at a time, and the cloud-password prompt. Verify a UI test with a fake cloud in the fixture build, and on the device a Windows edit reaching the iPhone and back through Yandex Disk.

## 8. Settings, backups and reset

- [ ] 8.1 Add a script that generates `Localizable.strings` (en, ru) from `Erapkey.Language` resx files plus iOS-only strings, run before the build. Pass the preferred culture to Core and add the Language row that opens the app's iOS Settings page. Verify a UI test in Russian via launch arguments with Russian screenshots.
- [ ] 8.2 Add Appearance (system/light/dark, applied at once, persisted) and the idle lock timeout list. Verify UI tests and dark screenshots.
- [ ] 8.3 Add Backups: list with date and reason, restore with confirmation (backup of the current vault first), and export of the vault or a backup to Files (encrypted only). Verify contract tests for restore, and a UI test for the export picker path.
- [ ] 8.4 Add Change master password: check the current one, replace `biometric.dat` if enabled, and let the next sync prompt for the cloud password. Verify contract tests for success and a wrong current password, and on the device that Face ID still unlocks after the change.
- [ ] 8.5 Add Reset this device: confirmation listing what is lost; deletes the data folder and Keychain items, leaves the cloud alone, and returns to first run. Verify a UI test and a contract test that the folder is empty afterwards.
- [ ] 8.6 Add About with the app version and build number, Core version and license links. Verify the screenshot shows the version passed by CI.

## 9. Release delivery

- [ ] 9.1 Add a macOS job to `dotnet-desktop.yml` that builds the release `ios-arm64` app unsigned, packages `Erapkey-<version>.ipa`, and uploads it to the same draft release after the Velopack upload. Verify a release run has the `.ipa` asset next to the desktop files, and that a desktop install still sees the update.
- [ ] 9.2 Add an optional signing step that runs only when the certificate, profile and (optionally) App Store Connect API key secrets exist: sign ad hoc and optionally upload to TestFlight. Verify the job skips cleanly without the secrets. If the paid program is bought, verify the signed `.ipa` installs without re-signing.
- [ ] 9.3 Document installation from Windows in `docs/ios.md` and `docs/ru/ios.md`: a re-signing installer with a separate Apple ID, Developer Mode, the 7-day renewal, and the paid-program route. Verify by following the steps to install the release `.ipa` on the owner's iPhone.

## 10. Integration checks

- [ ] 10.1 Run a round trip on real devices: a vault created on Windows is imported to the iPhone, edited there, synced through Yandex Disk and Google Drive, and opened on Windows. Verify no entries are lost or duplicated.
- [ ] 10.2 Check that the Windows app is unchanged: full `Erapkey.Core.Tests` passes, plus a Debug smoke run with `ERAPKEY_DATA_DIR` set to a throwaway folder covering unlock, Windows Hello offer and sync (never launch Release output, which uses the real vault). Verify the tests pass on the Windows PR check and the smoke run succeeds.
- [ ] 10.3 Run `openspec validate add-ios-swiftui-app --strict` and verify it passes.

## Workflow follow-up

- Archive the change after the iPhone app is installed from a GitHub Release and used with the real vault.
- AutoFill credential provider and iOS passkeys: propose as a separate change.
