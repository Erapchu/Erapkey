# Design

## Context

See proposal.md for the motivation. The starting point is the branch `experiment/ios-swiftui-nativeaot`:

- `Erapkey.NativeBridge` is a NativeAOT shared library (`net11.0`, `PublishAot`, `NativeLib=Shared`) with two exports: `erapkey_read_vault` (stateless, returns JSON display rows) and `erapkey_free`. A third export, `erapkey_read_demo`, exists only in simulator builds.
- `Erapkey.SwiftUI` is one 258-line Swift file, compiled with plain `swiftc` against a C header. The script `Build-SwiftUIPreview.sh` wraps the `.dylib` as `ErapkeyBridge.framework` by hand.
- CI (`ios-swiftui-preview.yml`, `macos-15`, Xcode 26.3) boots an iOS 26 simulator, launches the app with `--capture-*` flags and takes three screenshots.

Constraints found in the code:

- `Erapkey.Core` is already `net11.0` with `IsAotCompatible`. Windows-only types are marked `[SupportedOSPlatform("windows")]` and `CA1416` is an error, so the iOS build cannot reach them by accident.
- Most of the vault API (`CredentialsCryptoService`) is `internal`. WinUI and the web prototype get it through `InternalsVisibleTo`.
- Orchestration lives in WinUI view models and `App.xaml.cs`, not in Core:
  - unlock flow: `UnlockViewModel`, 203 lines
  - sync and last-sync time: `SettingsViewModel.SyncAsync`
  - entry editing: `EntryData`, 979 lines; `PasswordsViewModel`, 736 lines
- `Constants` computes the data directory once, in a static initializer, from `LocalApplicationData`. Only Debug builds can redirect it, through `ERAPKEY_DATA_DIR`.
- `OAuthProvider` supports only a loopback `HttpListener` redirect. `experiment/blazor-wasm` (not merged) already splits it into `BuildAuthorizationUri` and `ExchangeCodeAsync`, and makes the Yandex `DeviceId`/`DeviceName` configurable.
- Desktop releases are made by `dotnet-desktop.yml` (manual dispatch on `master`, Velopack, GitHub Release per version tag). OAuth client IDs come from CI secrets.
- Windows Hello keeps the wrapped vault key in `windowsHello.dat` and requires the master password every 14 days (`WindowsHelloUnlock.MasterPasswordInterval`).
- There is no Mac in the development loop. Every build, test and look at the UI happens in hosted CI.

## Goals / Non-Goals

**Goals:**

- One implementation of vault logic: Core. Swift code holds UI state and iOS integrations only.
- A bridge contract that is small at the C level and testable as plain .NET code on Windows.
- A CI loop that gives enough confidence without a Mac: contract tests on any OS, UI flow tests and screenshots in a simulator, an installable `.ipa` per release.
- No behaviour change for the Windows app.

**Non-Goals:**

- iPad layouts, landscape and multi-window. The app is iPhone-only and portrait-only, as in the prototype.
- AutoFill credential provider, iOS passkeys and widgets. They are a separate change.
- Moving WinUI onto the new Core session facade. It is designed so WinUI could use it later, but this change leaves WinUI as is.
- App Store publication.

## Decisions

### 1. Thick Core, thin Swift

All vault behaviour is called through the bridge. Swift does not parse vault files or reimplement merge, trash, groups, ordering, search, TOTP, card validation or SSH key handling.

- *Alternative: port the logic to Swift.* Rejected. Two implementations of the vault format and merge would drift, and drift corrupts shared vaults.
- *Alternative: .NET for iOS (UIKit bindings or MAUI) instead of SwiftUI.* Rejected. The owner wants a native SwiftUI app, and the prototype shows the bridge cost is acceptable.

### 2. A narrow C ABI with JSON commands

The C surface stays fixed at a handful of exports:

```
erapkey_version()                          -> int   (contract version)
erapkey_session_create(config_json)        -> session handle or 0
erapkey_call(session, request_json)        -> response_json (UTF-8, caller frees)
erapkey_set_event_handler(session, fn, ctx)
erapkey_session_destroy(session)
erapkey_free(ptr)
```

`request_json` is `{"cmd": "entries.list", "args": {...}}`. The response is either `{"ok": true, "result": ...}` or `{"ok": false, "error": {"code": "...", "message": "..."}}`. DTOs are C# records serialized with a source-generated `JsonSerializerContext`, which is AOT-safe, and Swift mirrors them as `Codable` structs. Every exported function catches all exceptions at the boundary.

Command groups:

- `session` (unlock, unlockBiometric, lock, state)
- `entries` (list, get, reveal, save, trash, restore, purge, history)
- `groups`
- `totp` (code, parseLink, parseImage)
- `ssh.generate`
- `cloud` (status, beginConnect, completeConnect, disconnect, sync)
- `backups` (list, restore, export)
- `settings` (get, set)
- `vault` (create, import, changePassword, export, reset)
- `biometric` (enable, disable)

Alternatives:

- *One C export per operation.* Rejected. The header would change with every feature, and each export needs hand-written marshalling on both sides.
- *A binary format such as protobuf or FlatBuffers.* Rejected. It adds a dependency and a code generator for payloads that are small.

### 3. Calls block, can run concurrently, and Swift keeps them off the main thread

`erapkey_call` runs the command to completion on the calling thread. A NativeAOT library has no `SynchronizationContext`, so awaiting Core's async methods with `GetAwaiter().GetResult()` is safe there. Swift runs each call in `Task.detached` behind an `actor CoreClient` wrapper, and publishes results to `@Observable` stores on the main actor.

Calls may overlap: `session.lock` must interrupt `cloud.sync`. Core already serializes vault writes (`AsyncKeyedLocker`), and `lock` calls `SyncService.CancelTransfers()` before clearing the key.

- *Alternative: async exports with completion callbacks.* Rejected for now. Blocking calls on background tasks are simpler, and only sync is long.

### 4. Events through one registered C callback

Sync stages (`SyncService.SyncStateChanged`) and "vault changed" notifications go to the Swift app through a `@convention(c)` function pointer plus a context pointer, carrying a small JSON payload. Swift hops to the main actor before touching UI state.

### 5. Cloud-password prompt as a result, not a reverse call

`SyncService.Synchronize` takes `Func<Task<string>> userPasswordRequired`. The bridge supplies a function that either returns the cloud password given in `args.cloudPassword` or ends the sync with the error `needs_cloud_password`. Swift then asks the owner and calls `cloud.sync` again with the password. Each attempt downloads the cloud copy again, as `SyncService` already does, so a retry is safe. This avoids blocking a .NET thread on a Swift dialog.

### 6. A session facade in Core

A new `VaultSession` type in Core (`Erapkey.Core/Sessions/`) owns one unlock:

- `CredentialsCryptoService`, `SyncService` and `CloudServiceProvider` for that unlock
- the post-unlock steps: purge expired trash, daily backup
- recording the last sync time
- biometric unlock state
- applying an edit DTO onto an existing `Credential`

It is built from public and internal Core APIs and has no UI types. The bridge only maps JSON to `VaultSession` calls. This keeps reusable logic in Core, as the project already decided, and lets WinUI move to the same facade later.

- *Alternative: put the orchestration in the bridge project.* Rejected. It would be a third copy of the logic, next to WinUI and the web prototype, in a project that does not run on Windows CI.

### 7. Edits are applied as patches onto the stored entry

`entries.save` carries the entry ID and the fields the iPhone UI edits. `VaultSession` loads the stored `Credential`, overwrites only those fields, and saves through `EditCredential`, which records password history and modification time. Fields the iPhone does not edit (extra fields it shows read-only, future additions) survive unchanged. A new vault format version is refused at unlock by the existing `UnsupportedVaultVersionException`, so an older iPhone build never rewrites a newer vault.

### 8. The host sets the data directory

`Constants` gets a `ConfigureDataDirectory(string path)` method. It must be called before the first use of any path, and throws if paths were already computed. Windows never calls it, so its behaviour is unchanged. `erapkey_session_create` receives the directory in `config_json`. Swift passes `Application Support/Erapkey` inside the app container, which is not visible in Files, and the culture from `Locale.preferredLanguages` for `LocalizationManager`.

### 9. Keychain use: a device key and a biometric wrap key

Core does not P/Invoke `Security.framework`. Building CF dictionaries from C# is fragile under AOT. Swift owns the Keychain and passes keys in:

- **Device key.** At first launch Swift creates 32 random bytes in the Keychain (`kSecAttrAccessibleWhenUnlockedThisDeviceOnly`) and passes them in `config_json`. Core gets a new `KeyedUserDataProtector : IUserDataProtector` that uses AES-GCM with this key, and token holders use it in place of DPAPI. `ThisDeviceOnly` items are not restored onto another phone, so cloud accounts read as disconnected there, as the spec requires.
- **Biometric wrap key.** Enabling biometrics makes Swift create a second random key in a Keychain item with `SecAccessControl(.biometryCurrentSet)`. Core encrypts the vault key with it, together with the time of the last master-password unlock, into `biometric.dat` (AES-GCM). This mirrors `windowsHello.dat`. On unlock, Face ID releases the wrap key, Swift passes it to `session.unlockBiometric`, and Core decrypts and checks the 14-day rule (`MasterPasswordInterval`, moved to Core so both platforms share it). The vault key itself never reaches Swift.

- *Alternative: store the raw vault key in the biometric Keychain item.* Rejected. It hands the key to Swift, and the 14-day rule would have to be enforced in Swift.
- *Alternative: a Secure Enclave P-256 key with ECIES wrapping.* Possible later as hardening. The biometric ACL on a Keychain item already gives device binding and biometry-change invalidation.

### 10. OAuth with ASWebAuthenticationSession

The OAuth split from `experiment/blazor-wasm` (`BuildAuthorizationUri`, `ExchangeCodeAsync`, configurable Yandex `DeviceId`/`DeviceName`) is brought into this change. If that branch lands first, this change uses it. The connect flow:

1. `cloud.beginConnect(provider)`. Core creates `state` and the PKCE verifier, keeps them in the session, and returns the authorization URL and the callback scheme.
2. Swift opens `ASWebAuthenticationSession` with that URL and callback scheme.
3. `cloud.completeConnect(callbackUrl)`. Core checks `state`, exchanges the code, and saves the token through the token holder.

Redirect URIs:

- **Google:** an iOS OAuth client (no client secret), with redirect `com.googleusercontent.apps.<id>:/oauth2redirect`. `GoogleOAuthProvider` needs a mode where the secret is not required.
- **Yandex:** the custom-scheme redirect `erapkey://oauth/yandex`. The Yandex OAuth app accepted it as a Redirect URI of its "Web services" platform (2026-12-13), next to the desktop loopback redirects, so the same client ID serves Windows and iPhone. If an authorization in a browser does not end at this URL, a Universal Link fallback needs an HTTPS domain.

Client IDs are injected at build time from CI secrets into a generated `Config.json` in the app bundle, as the desktop workflow does. Without them, cloud sync shows as not configured.

### 11. UI structure

- **Platform and state:** SwiftUI, iOS 17 minimum (needed for `@Observable`; the prototype already targets 17), iPhone and portrait only.
- **Root:** a `NavigationStack` over the entry list, with a search field, sort menu, group sections, pull-to-refresh for sync, and toolbar items for Trash, Settings and Lock.
- **Screens:** entry details push from the list, and editing is a sheet. Settings is a pushed `Form` with sections that mirror WinUI pages: Appearance, Security, Cloud Sync, Backups, About.
- **QR codes:** `DataScannerViewController` (VisionKit) reads them from the camera, and `PhotosPicker` with Vision reads them from images. Only the decoded `otpauth://` string goes to Core (`totp.parseLink`). ZXing in Core stays for Windows.
- **Clipboard:** `UIPasteboard.general.setItems(_, options: [.localOnly: true, .expirationDate: now + 30s])`.
- **Locking:** on `scenePhase == .background`, the app covers the window with a privacy view and then calls `session.lock`. Idle time is measured from the last touch through a window-level gesture recognizer.

### 12. Localization through the iOS per-app language

Swift strings come from `Localizable.strings` (en, ru). A build script generates these files from `Erapkey.Language/Properties/Resources*.resx` for shared keys and merges iOS-only strings from `Erapkey.SwiftUI/Resources/`. The in-app Language row opens the app's page in iOS Settings (`UIApplication.openSettingsURLString`), where iOS offers its own per-app language choice. The chosen culture is passed to Core for its own messages.

- *Alternative: an in-app language override (`AppleLanguages` plus restart).* Rejected. It is not supported API and needs a restart anyway.

### 13. Xcode project generated by XcodeGen

`Erapkey.SwiftUI/project.yml` describes:

- the app target, with asset catalog, Info.plist keys (`NSFaceIDUsageDescription`, `NSCameraUsageDescription`, URL schemes) and entitlements
- a UI test target
- the prebuilt `ErapkeyBridge.framework` as an embedded dependency

CI runs `xcodegen` and then `xcodebuild`. The generated `.xcodeproj` is not committed, so every reviewable file is plain text editable on Windows. The NativeAOT step from the prototype script stays as a pre-build script. It runs once for `iossimulator-arm64` (CI tests) and once for `ios-arm64` (release).

- *Alternative: keep plain `swiftc`.* Rejected. Asset catalogs, string catalogs, entitlements and a test target need the Xcode build system.
- *Alternative: Tuist.* Rejected. Its manifests are Swift code, which is heavier to edit without a Mac. XcodeGen's YAML is enough.

### 14. Testing without a Mac

- **Contract tests (any OS).** A new test project, `Erapkey.NativeBridge.Tests`, calls the command dispatcher in-process, without going through the C exports, against temporary vault folders. It runs in the existing PR checks on Windows.
- **UI flow tests (CI simulator).** An XCUITest target drives unlock, search, open, copy, edit, trash and restore, plus a settings round trip. It attaches screenshots for every screen in light and dark, and the CI script extracts them from the `.xcresult` into the job artifact. The fixture vault is created through Core by a `DEBUG`-only bridge command enabled by a launch environment variable. Release builds compile it out, and the build script checks the export table as the prototype does.
- **Cloud sync** is not exercised in CI, because it needs real accounts. Its merge logic is covered by existing Core tests and the contract tests.

### 15. Delivery: unsigned `.ipa` first, signing optional

The release job runs on `macos-15` in the existing release workflow, next to the Windows build. It:

1. builds `ios-arm64` with `CODE_SIGNING_ALLOWED=NO`
2. zips `Payload/Erapkey.app` into `Erapkey-<version>.ipa`
3. uploads it to the same GitHub Release as the desktop build

The version therefore matches the desktop version, and the iPhone app is updated with every vault format change. Velopack only reads its own feed assets, so an extra `.ipa` asset does not disturb desktop updates. Per-push CI builds stay workflow artifacts and are not releases.

Ways to install from Windows:

| | Free Apple ID | Paid Apple Developer Program ($99/yr) |
|---|---|---|
| Install from Windows | Re-signing installer (Sideloadly or AltStore) signs the unsigned `.ipa` with the Apple ID | Same, or CI signs ad hoc for the registered iPhone UDID; or upload to TestFlight from CI and install from the TestFlight app |
| Lifetime of an install | 7 days, then re-install (data stays) | 1 year (ad hoc profile) or 90 days per TestFlight build |
| Limits | 3 sideloaded apps per device; some capabilities unavailable | Full capabilities, including App Groups and AutoFill for the later change |
| Keychain, Face ID, camera | Work | Work |
| What CI needs | Nothing | Distribution certificate (.p12), provisioning profile, App Store Connect API key, as secrets |

The pipeline does not depend on the choice. Without signing secrets, it publishes the unsigned `.ipa`. With them, an extra step signs it (`codesign` plus the embedded profile, or `xcodebuild -exportArchive`) and can upload to TestFlight. Recommendation: start with a free Apple ID while building the app. Buy the paid program when the weekly re-install gets in the way, and at the latest before the AutoFill change, which needs App Groups.

## Risks / Trade-offs

- **[No Mac, so UI issues are found late and only through CI]** → XCUITest flows plus screenshots of every screen on each push. Keep the screens standard SwiftUI (`List`, `Form`, `NavigationStack`) so layout surprises stay rare. CI time on macOS runners is the cost.
- **[Secrets cross into Swift `String`s and cannot be zeroed]** → Secrets are fetched only per field on request (`entries.reveal`), are not kept in stores longer than the view, and the process is locked on background. Windows has the same limit with .NET strings.
- **[NativeAOT on a real `ios-arm64` device has not run yet; the prototype ran only in the simulator]** → The first milestone ends with installing the read-only build on the owner's iPhone, before editing and sync are built on top.
- **[Bridge DTOs and Swift `Codable` types drift apart]** → One contract version number, checked at startup. Contract tests serialize every DTO, and Swift UI tests decode real responses.
- **[The iPhone becomes a third writer to the cloud vault]** → Reuse `SyncService` unchanged, with its re-download-before-upload loop. Add contract tests that merge phone-plus-two-desktop edit sequences.
- **[Re-signing tools need the owner's Apple ID password]** → Recommend a separate Apple ID for sideloading, or the paid program with CI signing, so no third-party tool sees the main account.
- **[Yandex rejects custom-scheme redirects]** → A Universal Link on an HTTPS domain (GitHub Pages already hosts the project) as fallback. This needs an `apple-app-site-association` file, and Universal Links require a paid team ID.
- **[Larger app size from NativeAOT Core with BouncyCastle, zxcvbn and ZXing]** → Acceptable for personal distribution. Measure in CI and trim ZXing from the iOS build later if it matters.
- **[Lock on every background is strict: copy, switch, paste, come back means unlocking again]** → Face ID makes the return quick. A grace period can be added later without changing the bridge.

## Migration Plan

- No data migration. The iPhone app starts empty and gets the vault by import or cloud sync.
- Core changes are additive: the OAuth split, `ConfigureDataDirectory`, `KeyedUserDataProtector`, `VaultSession`, and moving `MasterPasswordInterval`. They ship with the next desktop release, and Windows behaviour is unchanged (existing tests plus a desktop smoke run).
- The prototype branch is merged as the base. Its preview workflow is replaced by the new iOS workflow.
- Rollback: remove the iOS job from the release workflow. Desktop releases are unaffected.

## Open Questions

- Yandex accepted `erapkey://oauth/yandex` in the app settings. Still to confirm: a browser authorization ends at that URL (task 2.5).
- Google: the iOS OAuth client (and so its `com.googleusercontent.apps.<id>:/oauth2redirect` redirect) is not created yet; it is needed before task 7.3.
- Free Apple ID or paid program: decided by the owner during implementation. The pipeline supports both (Decision 15).
- Should the app show a grace period before locking on background? This can be added later as a setting.
