# iPhone app

Status: **in development** on `feature/ios-swiftui` (OpenSpec change `add-ios-swiftui-app`). The app opens, browses, creates and edits entries (one-time code setup included), manages groups and the trash, copies from a vault, and locks itself. Face ID, cloud sync, settings and release delivery are not built yet.

**On a device.** The unsigned CI build `0.0.0-ci.3` (`ios-arm64`, Release), re-signed with an Apple ID at install, ran on the owner's iPhone on 2026-12-13: a vault copied from Windows was imported from Files, unlocked and browsed without problems. NativeAOT Core works on a real device, not only in the simulator.

Code: `Erapkey.SwiftUI/` (SwiftUI app, XcodeGen `project.yml`, UI tests), `Erapkey.NativeBridge/` (Core as a NativeAOT library with a C ABI), `Erapkey.Core/Sessions/` (`VaultSession`, `EntryTexts`). Tests: `Erapkey.NativeBridge.Tests/` (the bridge contract, on any OS), `Erapkey.SwiftUI/UITests/` (UI flows in the simulator). Build: `.github/scripts/Build-iOS.sh`, workflow `.github/workflows/ios.yml`.

## Architecture

```
SwiftUI views ── AppModel (@MainActor) ── CoreClient (actor)
                                              │  erapkey_call(session, {"cmd":..., "args":...})
                                              ▼
                                ErapkeyBridge.framework  (Erapkey.NativeBridge, NativeAOT)
                                              │  BridgeSession: command table, JSON <-> records
                                              ▼
                                Erapkey.Core: VaultSession, CredentialsCryptoService, SyncService, ...
```

- **Core does the vault work.** Swift never reads the vault file, orders or searches entries, computes TOTP codes or validates cards. Swift holds UI state and the iOS parts: Keychain, the pasteboard, file pickers, later Face ID and the web sign-in sheet.
- **One session per process.** `erapkey_session_create` builds the services of the app (the counterpart of `AppServices` on Windows) for the data folder the app passes: `Application Support/Erapkey` inside the app container, which Files does not show. Every unlock gets its own DI scope inside `VaultSession`; locking disposes it and clears the key.
- **The app passes keys in.** Core does not call the Keychain. Swift creates a 32-byte device key in the Keychain (`WhenUnlockedThisDeviceOnly`) and passes it in the session configuration; Core protects cloud tokens with it (`KeyedUserDataProtector`, AES-GCM).

## C ABI

Declared in `Erapkey.SwiftUI/Sources/Core/ErapkeyBridge.h`, exported by `Erapkey.NativeBridge/Exports.cs`. The build checks that the library exports exactly these functions.

| Function | Purpose |
|---|---|
| `int32_t erapkey_version(void)` | Contract version. The app shows an error screen and stops if it differs from `CoreContract.version`. |
| `intptr_t erapkey_session_create(const char *config_json)` | Starts the session. Returns 0 on failure; the reason goes to standard error. |
| `intptr_t erapkey_call(intptr_t session, const char *request_json)` | Runs one command to completion and returns the response JSON. |
| `void erapkey_set_event_handler(intptr_t session, handler, intptr_t context)` | Sets or clears (NULL) the event callback. |
| `void erapkey_session_destroy(intptr_t session)` | Locks the vault and releases the session. |
| `void erapkey_free(intptr_t pointer)` | Frees a string returned by the bridge. |

**Memory.** Strings passed in are UTF-8, NUL-terminated and borrowed for the call only. Every string the bridge returns is allocated by the bridge and must be freed with `erapkey_free`, exactly once. The event JSON passed to the handler is valid only during the callback; the bridge frees it.

**Threads.** `erapkey_call` blocks until the command ends, so the app calls it from detached tasks, never from the main thread. Calls on one session may overlap: a lock can arrive while a long command runs. Events may arrive on any thread; `CoreClient` turns them into an `AsyncStream` that `AppModel` reads on the main actor.

**Exceptions.** No export lets a .NET exception escape. A failed command becomes an error response; a failure in the export itself becomes the `internal` error.

### Session configuration

```json
{
  "dataDirectory": "/…/Application Support/Erapkey/",
  "deviceKey": "<base64 of 32 bytes>",
  "culture": "ru-RU",
  "yandex": { "clientId": "…", "redirectUri": "erapkey://oauth/yandex", "deviceId": "…", "deviceName": "…" },
  "google": { "clientId": "…", "redirectUri": "com.googleusercontent.apps.…:/oauth2redirect" }
}
```

The data folder is process-wide (`Constants.ConfigureDataDirectory`): a second session in the same process must use the same folder. Without `deviceKey`, cloud sign-ins cannot be kept. `culture` sets the language of Core's own texts, such as month headers in the entry list.

## Commands

A request is `{"cmd": "<name>", "args": {…}}`; `args` is left out for commands without arguments. A response is `{"ok": true, "result": …}` or `{"ok": false, "error": {"code": "…", "message": "…"}}`. Field names are camelCase, enums are strings (`"Login"`, `"Descending"`), times are Unix milliseconds (UTC), IDs are GUID strings.

| Command | Arguments | Result |
|---|---|---|
| `app.info` | — | `contractVersion`, `coreVersion`, `vaultExists`, `unlocked`, `fixtureAvailable` |
| `session.state` | — | `vaultExists`, `unlocked` |
| `vault.create` | `password` | `{}`; the new vault is unlocked |
| `vault.import` | `path`, `password` | `{}`; the file is copied into the data folder only if the password opens it, then unlocked |
| `session.unlock` | `password` | `{}` |
| `session.lock` | — | `{}` |
| `entries.list` | `query?`, `groupId?` | `sort`, `order`, `total`, `items` (rows), `groups` |
| `entries.get` | `id` | the entry without secrets, with `login`, `card`, `host` or `sshKey` details |
| `entries.reveal` | `id`, `field`, `index?` | `value` of one secret field |
| `entries.save` | an entry patch (below) | `entry`: the saved entry as `entries.get` returns it |
| `entries.trash` | `id` | moves the entry to the trash; it keeps its data and group |
| `entries.move` | `ids`, `groupId` | puts the entries into the group; the nil UUID takes them out of their groups |
| `trash.list` | — | `retentionDays`, `items`: id, kind, title, subtitle, `groupId`/`groupName` it returns to, `deletedAt`, `purgeAt` |
| `entries.restore` | `ids` | brings entries back from the trash, into their group while it exists |
| `entries.purge` | `ids` | deletes entries for good; ids of entries outside the trash are ignored |
| `groups.save` | `id?`, `name`, `icon?` | creates (no `id`) or renames a group; returns `id`, `name`, `icon` |
| `groups.delete` | `id` | deletes the group; its entries stay, without a group |
| `totp.code` | `id` | `code`, `secondsLeft`, `period` |
| `totp.parseLink` | `text` | `issuer`, `account`, `digits`, `period`, `algorithm`, current `code`, `secondsLeft`; never the secret |
| `ssh.generate` | `comment?` | `privateKey`, `publicKey`, `keyType`, `fingerprint` of a new Ed25519 key without a passphrase |
| `card.check` | `number` | `brand` detected from the number, `valid` (Luhn check, 12–19 digits) |
| `settings.get` | — | `sort`, `order`, `idleLockTimeout`, `theme` |
| `settings.set` | any of `sort`, `order`, `idleLockTimeout`, `theme` | the settings after the change, saved to `settings.json` |
| `debug.seedFixture` | `password` | `{}`; test builds only, see [Testing](#testing) |

**Rows and details carry no secrets.** A list row has the title, a subtitle (user name, masked card number, `user@host`, key comment), the website, the group, the section header and dates. `entries.get` says which secrets exist (`hasPassword`, `hasCvv`, `hasPrivateKey`, …). The secret itself comes from `entries.reveal` with one of the fields `password`, `history` (with `index` from the login's `history` list), `cardNumber`, `cvv`, `pin`, `privateKey`, `passphrase`, when the owner taps show or copy.

**Saving is a patch.** `entries.save` takes `id` (none for a new entry), `kind` (for a new entry), `title`, `notes`, `groupId` and one block of the type: `login` (`username`, `website`, `password`, `totp`), `card` (`holder`, `number`, `expiry`, `cvv`, `pin`, `brand`), `host` (`hostname`, `port`, `username`, `sshKeyId`) or `sshKey` (`privateKey`, `publicKey`, `passphrase`). A missing field keeps the stored value and an empty string clears it. The nil UUID (`00000000-…`) as `groupId` or `sshKeyId` means "none", and `brand: "Unknown"` detects the network from the number. Everything the patch has no field for stays as stored: extra fields, the one-time code settings, data a newer desktop version adds. Core sets the modification time (and the creation time of a new entry), adds the replaced password to the history, stores the card number grouped, and reads the public key from a pasted private key. The editor on the iPhone reads the entry's secrets when it opens and sends only the fields the owner changed.

**One-time codes.** The login editor takes a key from the camera (VisionKit `DataScannerViewController`, on devices that support it), from an image picked in Photos (Vision reads its QR code on the device), or from the text field, typed or pasted with the system Paste button (which does not ask for pasteboard access). Only the decoded text goes to Core: `totp.parseLink` shows what it read, and `login.totp` in the patch stores it. Core accepts an `otpauth://totp/` link or a Base32 secret, with 6 or 8 digits; `hotp` links and other text are refused with `invalid_entry`. An empty `totp` removes the code.

**Groups and trash.** Groups keep the Windows icon glyphs; the app shows an SF Symbol for each of the 18 desktop icons and a folder for any other. Deleting a group leaves its entries without a group. The trash follows the Windows rules: an entry stays there for 30 days and keeps its group; restoring puts it back into that group if it still exists. Core deletes the expired entries after each unlock and whenever the trash is listed. Deleting for good asks first and works only on entries already in the trash.

**Order and search** follow the desktop app: `EntryOrdering` with the saved sort and order, `CredentialSearch` over the same texts as on Windows. `header` is the section a row belongs to: the first letter for name and website sorting, the month for date sorting.

### Error codes

| Code | Meaning |
|---|---|
| `locked` | The vault is locked; the app returns to the unlock screen. |
| `wrong_password` | The master password is wrong, or the file is not an Erapkey vault. |
| `unsupported_vault_version` | A newer Erapkey wrote the vault; this app must be updated first. |
| `no_vault` | There is no vault in the data folder yet. |
| `vault_exists` | Create or import was asked for while a vault exists. |
| `password_too_short` | A new master password has fewer than 8 characters. |
| `wrong_key` | A saved key (later: Face ID) no longer opens the vault. |
| `not_found` | No such entry, history item or one-time code. |
| `conflict`, `needs_cloud_password` | Reserved for editing and cloud sync. |
| `network` | A network request failed. |
| `cancelled` | The command was cancelled, for example by a lock. |
| `invalid_request` | The request JSON or its arguments are not valid. |
| `invalid_entry` | The entry or group cannot be saved as it is (no name, a port out of range, another type, a key that is not a one-time code key); the message says why. |
| `unknown_command` | No command with that name (an app newer than its bridge). |
| `internal` | Anything else. The message is generic; details go to the log, not to the app. |

### Events

The handler gets JSON like `{"event": "state", "unlocked": false}`. `state` is sent after every unlock and lock, including a lock the app did not ask for. Sync stages will be added as `{"event": "sync", "stage": "…"}`.

## Building

There is no Mac in the development loop: everything is built in GitHub Actions on `macos-15` with Xcode 26.3, by `.github/workflows/ios.yml`. It runs on pushes that touch the iOS app, the bridge, Core or the language resources, and by manual dispatch. Hosted macOS runners are free for this public repository.

`Build-iOS.sh` has three modes:

- `framework sim|device` publishes `Erapkey.NativeBridge` with NativeAOT for `iossimulator-arm64` or `ios-arm64`, wraps the library as `Erapkey.SwiftUI/Frameworks/ErapkeyBridge.framework`, and checks the export table. The device build must not contain the test fixture.
- `test` builds the simulator framework, generates the Xcode project with XcodeGen, runs the UI tests and extracts their screenshots into `build/ios/screens/`.
- `ipa <version>` builds the device framework and the Release app without signing, and packs `build/ios/Erapkey-<version>.ipa`.

The workflow uploads the screenshots, the `.xcresult` bundle with logs, and the unsigned `.ipa` as artifacts. Per-push `.ipa` files are for trying a build; releases will attach the `.ipa` to the desktop GitHub Release.

The generated `Erapkey.xcodeproj`, the framework, `Info.plist` and the app icon PNG are not committed (`Erapkey.SwiftUI/.gitignore`), so every file of the app is plain text that can be edited on Windows.

## Testing

- **Contract tests** (`Erapkey.NativeBridge.Tests`, any OS, part of the Windows PR check) drive `BridgeSession` in-process with the same JSON the app sends, on a temporary data folder. They check every command and error code, and that list and detail results carry no secrets.
- **Unit tests** (`Erapkey.SwiftUI/Tests`, hosted in the app) cover Swift-only logic: pasteboard options, code and address formatting, decoding the contract.
- **UI tests** (`Erapkey.SwiftUI/UITests`, simulator) launch the Debug app with a launch environment:
  - `ERAPKEY_RESET=1` deletes the data folder before Core starts;
  - `ERAPKEY_FIXTURE=1` creates a synthetic vault through Core when there is none (`ERAPKEY_FIXTURE_PASSWORD`, default `fixture-master-password`);
  - `ERAPKEY_IMPORT_FIXTURE=1` (with the fixture) moves the new vault file out of the data folder and offers it on the first-run screen as a file to import, as if picked in Files;
  - `ERAPKEY_IDLE_SECONDS=<n>` replaces the idle lock setting with a few seconds;
  - `ERAPKEY_APPEARANCE=light|dark` forces the appearance for screenshots.

  The flows: first run, create, import with a wrong and the right password, unlock with a wrong and the right password, every entry type in light and dark, search, sort kept across a relaunch, copy and paste, a one-time code changing with its period, locking on leaving the app and after idle time. The Files picker itself is checked on the device.

  The fixture vault has logins (one with a one-time code and two older passwords, one in a group), a valid and an expired card, a host and an Ed25519 SSH key. All its values are made up. The `debug.seedFixture` command exists only when the bridge is built with `-p:ErapkeyFixture=true`, which only the simulator build does; the launch environment is read only in Debug builds.

## Privacy and locking

- Secrets are fetched per field when shown or copied, and dropped when the row leaves the screen.
- Copying uses the system pasteboard as local-only (no Universal Clipboard) with a 30-second expiry.
- When the app leaves the foreground it covers the window and then locks the vault. The master password field is emptied after every attempt.
- The idle lock counts from the last touch anywhere in the window (a gesture recognizer on the window that never takes the touch) and uses the desktop setting `idleLockTimeout`.
- The app shares no folder with Files (`UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace` are not set; the release build checks it), so the imported vault is not visible there.
