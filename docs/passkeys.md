# Passkeys (specification)

Status: **in progress**. The vault and authenticator are implemented. The Windows provider is ready for integration testing with a Debug identity package. The browser calls Windows WebAuthn, the user picks Erapkey in the Windows passkey dialog, and Windows calls Erapkey. The browser extension is a planned second channel for Windows 10 and browsers that use a different WebAuthn implementation.

The authenticator lives in `Erapkey.Core/Services/Passkeys/` and the Windows provider in `Erapkey.Desktop/Services/Passkeys/`. The Core tests use Fido2NetLib to verify the authenticator.

```
site: navigator.credentials.create() / get()
  → browser → Windows WebAuthn (passkey dialog, the user picks Erapkey; Windows checks the origin)
  → IPluginAuthenticator.MakeCredential / GetAssertion in Erapkey.exe (COM)
  → PasskeyAuthenticator (Erapkey.Core): new P-256 key in Login.Passkeys, or a signature with the stored key
  → Windows → browser → site (public key on create, signature on get)
```

## Goals

- Create and use passkeys on websites, with the private keys kept in the vault and synced like the rest of it.
- Keep a passkey together with the password and TOTP of the same account, in one login entry.
- Be offered in the Windows passkey dialog and in browser autofill on Windows 11 (plugin provider). The browser extension (Windows 10, other browsers) reuses the same authenticator.
- Never hand out a private key: Windows, the browser and sites receive signatures only.

Not in the first version: passkeys for native applications other than browsers on Windows 10, hybrid sign-in (QR code, phone as authenticator), the extensions `prf`/`hmac-secret`, `largeBlob` and `credBlob`, attestation other than `none`, import and export (see [Later](#later)).

## Terms

| Term | Meaning |
|---|---|
| RP, rpId | Relying party: the site. Its ID is a domain, such as `github.com`. |
| Credential ID | Random bytes that name one passkey to the site. |
| User handle | Opaque ID of the account at the site (up to 64 bytes), returned on sign-in. |
| UP, UV | User presence (the user did something) and user verification (PIN, biometrics or password). |
| Discoverable | A passkey the authenticator can list for an rpId without the site naming it. All Erapkey passkeys are discoverable. |
| Provider | The program that keeps the passkey: Erapkey, Windows Hello, a phone, a security key. |

## Data model

A passkey belongs to a **login entry**, not to a new entry type. A password, a TOTP and a passkey of one account are one entry, as in other password managers; merge, trash, groups and backups work without changes. A passkey with no matching login creates a new login without a password.

`LoginData` gets a list:

```jsonc
"Login": {
  "LoginField": {...}, "PasswordField": {...}, "SiteField": {...}, "Totp": {...} | null, "PasswordHistory": [...],
  "Passkeys": [
    {
      "CredentialId": "<base64>",            // 16 random bytes
      "RpId": "github.com",
      "RpName": "GitHub",
      "UserHandle": "<base64>",
      "UserName": "alice",
      "UserDisplayName": "Alice",
      "Algorithm": -7,                       // COSE: -7 ES256; -8 EdDSA and -257 RS256 later
      "PrivateKey": "<base64 PKCS#8>",       // null when Deleted
      "CreationTime": "<UTC>",
      "Deleted": false,
      "ModifiedAt": "<UTC>"
    }
  ]
}
```

Binary values are base64 (`System.Text.Json` writes `byte[]` so).

- `Passkeys` is missing or empty for most logins. More than one item is allowed (an account with passkeys for two rpIds, or a passkey recreated by the site), though the UI shows one per account in most cases.
- `PrivateKey` is the only secret. It never leaves `Erapkey.exe`: not to the extension, not to Windows, not to the clipboard.
- The signature counter is always **0** and is not stored. Synced passkeys cannot keep a counter consistent across devices, the WebAuthn spec allows 0, and a counter that changes on every sign-in would make every use a vault change to sync.
- A removed passkey stays as a tombstone: `Deleted: true`, `PrivateKey: null`, the other fields kept so the UI can say what was removed. See [Merge](#merge).
- `CredentialId`, `UserHandle` and `RpId` are read-only in the editor. The user may change `UserName` and `UserDisplayName` (the site does not see these) and remove the passkey.
- Passkeys change only through their own operations of `CredentialsCryptoService` (save from the authenticator, remove). Saving an entry from the editor keeps the passkeys the vault has, as it keeps the password history: an editor opened before a site created a passkey must not drop it.

### Vault version

`PasswordVault.CurrentVersion` becomes **7**: an older build would drop `Passkeys` on its next write. The table in [vault.md](vault.md#contents) gets a line "7 — adds passkeys: `Login.Passkeys`", and `LoginData.Clone` copies the list.

### Merge

Today a credential wins or loses as a whole by `LastModifiedTime` ([vault.md](vault.md#merge)). For passkeys this is not enough: a passkey created on one device and a password changed on another before sync would lose the passkey, and the user may be unable to sign in again. So, like the password history, passkeys of both versions are combined:

1. The winning credential is chosen as now.
2. Its `Passkeys` become the union of both versions by `CredentialId`.
3. For an ID present in both, the item with the later `ModifiedAt` wins; a tombstone wins over a live item with the same `ModifiedAt`.
4. Tombstones are kept as long as the entry: they are small, and dropping them would let a device that was offline bring a removed passkey back.

Restoring a backup ([vault.md](vault.md#restore)) does not lose passkeys either: a reverted entry keeps its current passkeys, and passkeys of the backup that are missing or removed now come back with `ModifiedAt` set to the time of the restore.

A passkey moved to another entry (see [UI](#ui-in-erapkey)) is a tombstone in the old entry and a new item with the same `CredentialId` in the new one; when looking up a credential ID only live items count.

## Authenticator

`Erapkey.Core/Services/Passkeys/PasskeyAuthenticator.cs` implements the two operations of a CTAP2 authenticator, independent of the channel. It is pure .NET (no Windows APIs), so it can serve macOS later.

### Create (`authenticatorMakeCredential`)

Input: `rpId`, `rpName`, user (handle, name, display name), `clientDataHash`, the list of accepted algorithms, the exclude list, whether UV was done.

1. If the vault has a live passkey for this `rpId` whose `CredentialId` is in the exclude list: after the user confirms, fail with `exists` (the site maps it to `InvalidStateError`).
2. If none of the accepted algorithms is supported (ES256 in the first version): `not_supported`.
3. Generate a P-256 key (`ECDsa.Create(ECCurve.NamedCurves.nistP256)`) and 16 random bytes for the credential ID.
4. If a live passkey with the same `rpId` and `UserHandle` exists, it is replaced (the site recreated it); otherwise the passkey goes into the login chosen in the confirmation window, or into a new login (`NameField` = `rpName`, `SiteField` = `https://<rpId>`, `LoginField` = user name).
5. Return the attestation object with format `none`:

```
attestationObject = CBOR { "fmt": "none", "attStmt": {}, "authData": authenticatorData }

authenticatorData =
  SHA-256(rpId)                  32
  flags                           1   UP 0x01 | UV 0x04 (only when done) | BE 0x08 | BS 0x10 | AT 0x40
  signCount = 0                   4   big-endian
  AAGUID                         16   Erapkey's, see below
  credentialId length             2   big-endian
  credentialId                   16
  credentialPublicKey             COSE_Key, CTAP2 canonical CBOR:
                                      { 1: 2, 3: -7, -1: 1, -2: x (32 bytes), -3: y (32 bytes) }
```

BE and BS (backup eligible, backed up) are always set: the passkey is synced with the vault.

### Get (`authenticatorGetAssertion`)

Input: `rpId`, `clientDataHash`, the allow list (may be empty), the chosen passkey, whether UV was done.

1. Candidates: live passkeys whose `RpId` equals the requested `rpId` exactly (the site asks for its rpId; the origin check is done before, see [rpId rules](#rpid-rules)). With a non-empty allow list, only those IDs.
2. The user picks one in the confirmation window (or it was picked in the inline list); no candidates: `not_found`.
3. `authenticatorData` = `SHA-256(rpId)`, flags `UP | UV? | BE | BS`, counter 0.
4. `signature` = ECDSA P-256 SHA-256 over `authenticatorData || clientDataHash`, DER-encoded (`DSASignatureFormat.Rfc3279DerSequence`).
5. Return the credential ID, `authenticatorData`, `signature` and the user handle.

### AAGUID

Erapkey has one fixed random AAGUID, a constant in `PasskeyAuthenticator`. Sites such as Google and Microsoft accounts show the provider name and icon by AAGUID from the community list [passkey-authenticator-aaguids](https://github.com/passkeydeveloper/passkey-authenticator-aaguids); Erapkey is added there with its icon once released. The Windows provider registers the same AAGUID in its `authenticatorGetInfo`.

### CBOR

`System.Formats.Cbor` in canonical CTAP2 mode (`CborConformanceMode.Ctap2Canonical`). The browser path needs only encoding (COSE key, attestation object); the Windows path also gets decoding helpers from Windows (see below).

### rpId rules

`Erapkey.Core/Services/Passkeys/RpId.cs`, for the browser path (Windows checks the origin itself):

1. The origin must be `https`, or `http://localhost` (also `*.localhost`) for development.
2. The rpId defaults to the origin's host. A given rpId must equal the host or be a parent domain of it (`login.example.com` may use `example.com`), compared label by label after IDN-to-punycode and lowercase, as `WebsiteMatcher` does.
3. The rpId must not be a public suffix (`co.uk`, `github.io`): `PublicSuffixList` decides.
4. IP addresses are accepted only as the exact host.

These rules match the WebAuthn "registrable domain suffix" check that browsers do.

### Tests

The authenticator output is checked by a real WebAuthn relying party library ([Fido2NetLib](https://github.com/passwordless-lib/fido2-net-lib)), referenced by `Erapkey.Core.Tests` only: register with `MakeCredential`, then verify a `GetAssertion` for the same credential. Plus fixed vectors for the COSE key and `authenticatorData`, the rpId rules and the merge rules.

## User consent and verification

Every create and every get needs the user's action in Erapkey or the inline list; there is no silent signing. The UV flag is set only when the user was actually verified:

| Channel | UV |
|---|---|
| Browser extension | Windows Hello gesture through the existing `NgcKey` (sign a random challenge with the unlock key), when Windows Hello unlock is set up. Otherwise the master password in the confirmation window, when the site requires UV (`userVerification: "required"`). |
| Windows provider | `WebAuthNPluginPerformUserVerification`: Windows shows its own Windows Hello prompt with the name of Erapkey. |

A locked vault first shows the unlock window, as an SSH agent request does (`SshAgentKeyStore`), and waits up to a minute. Unlocking counts as UV for that request.

## Channel 1: browser extension (optional)

Not needed on Windows 11 with the [Windows provider](#channel-2-windows-passkey-provider): Chrome and Edge show Erapkey through Windows. This channel is for Windows 10 and for browsers that do not use the Windows API, and comes after the Windows provider.

Works on Windows 10 and 11, in every Chromium-based browser with the extension, later in Firefox. Builds on the existing pairing, session and pipe ([browser-extension.md](browser-extension.md)).

### Interception

```
page ── navigator.credentials.create/get
  │  webauthn-main.ts   MAIN world, document_start, all frames: replaces the two methods
  │  window.postMessage
  ▼
webauthn-relay.ts       isolated world content script
  │  chrome.runtime.sendMessage
  ▼
background              takes the origin from sender.origin, never from the page
  │  session (existing), requests below
  ▼
Erapkey.exe             rpId check, confirmation window, PasskeyAuthenticator
```

- The MAIN world script replaces `navigator.credentials.create` and `get` for `publicKey` requests only, and `PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable`, `isConditionalMediationAvailable` and `getClientCapabilities` (all return true while Erapkey is reachable).
- The origin comes from `sender.origin` of the relay message. A page that posts fake messages to the relay can only ask for its own origin.
- The background builds nothing secret: Erapkey builds `clientDataJSON` from the origin and the challenge, hashes it and signs, and returns the JSON so the page gets exactly the bytes that were signed. `clientDataJSON` = `{"type":"webauthn.create"|"webauthn.get","challenge":"<base64url>","origin":"<origin>","crossOrigin":false}`, in this order.
- The answer is turned into an object with the prototype of `PublicKeyCredential` and of `AuthenticatorAttestationResponse` / `AuthenticatorAssertionResponse`, with `getTransports()` (`["internal"]`), `getAuthenticatorData()`, `getPublicKey()` (SPKI), `getPublicKeyAlgorithm()`, `getClientExtensionResults()` (`credProps: { rk: true }` when asked) and `toJSON()`, so that site libraries that check types or call these work.
- Errors map to `DOMException`: `cancelled` → `NotAllowedError`, `exists` → `InvalidStateError`, `not_supported` → `NotSupportedError`.
- **Fallback to the browser**: the original methods are kept. They are called when Erapkey is not running, the browser is not paired, the page is a cross-origin frame (first version), the request has `mediation: "conditional"` and the user picks nothing, or the user presses *Use another device or security key* in the confirmation window. The page then sees the browser's own dialog, as without the extension.
- The `signal` (`AbortSignal`) of the request cancels it: the background sends `cancel { requestId }` and Erapkey closes its window.

### Conditional mediation (autofill)

When the page calls `get` with `mediation: "conditional"`, the extension asks `getPasskeys` for the origin and adds the passkeys to the inline menu of the login field (the content script of [browser-extension.md](browser-extension.md#extension), not built yet). Choosing one sends `passkeyGet` with that credential ID; the click is the consent, as for a login fill. Until the inline menu exists, conditional requests go to the browser.

### Requests

Added to the existing session. The protocol version stays `1`; `status` and `hello` get `features: ["passkeys"]`, so a newer extension can tell whether the running Erapkey supports passkeys and falls back to the browser when not. The version check is an equality, so raising it would break every older extension.

| Request | Answer | Notes |
|---|---|---|
| `passkeyCreate { requestId, origin, rp, user, challenge, pubKeyCredParams, excludeCredentials, authenticatorSelection, extensions }` | `{ credentialId, clientDataJSON, attestationObject, authenticatorData, publicKey, publicKeyAlgorithm }` | All binary values base64url. Shows the confirmation window. |
| `passkeyGet { requestId, origin, rpId, challenge, allowCredentials, userVerification, credentialId? }` | `{ credentialId, clientDataJSON, authenticatorData, signature, userHandle }` | `credentialId` is set when the user already chose in the inline list. |
| `getPasskeys { origin, rpId }` | `passkeys: [{ credentialId, entryId, userName, userDisplayName }]` | For the inline list. No keys. Only after the rpId check. |
| `cancel { requestId }` | `{}` | Closes the confirmation window of that request. |

New errors: `cancelled`, `exists`, `not_supported`, `fallback` (the user chose another device: the extension calls the browser).

`IBrowserBackend` gets `ConfirmPasskeyCreateAsync` and `ConfirmPasskeyGetAsync` (the window), and a way to save the new passkey into the vault.

### Manifest

Interception needs content scripts on every page:

```json
"content_scripts": [
  { "matches": ["https://*/*", "http://localhost/*"], "js": ["webauthn-main.js"], "run_at": "document_start", "all_frames": true, "world": "MAIN" },
  { "matches": ["https://*/*", "http://localhost/*"], "js": ["webauthn-relay.js"], "run_at": "document_start", "all_frames": true }
]
```

This is a much wider permission than today's `activeTab` and is shown to the user on install and update; the store review looks at it too. The scripts contain no vault data and only forward WebAuthn calls.

### Confirmation window

`PasskeyConfirmWindow` in `Erapkey.Desktop`, shown over other windows like `SshAgentConfirmWindow`:

- **Create**: *Save a passkey for github.com?* The user name from the site, the browser, and where to save it: the logins whose site matches the rpId (best first) or *New login*. Buttons: **Save**, **Use another device**, **Cancel**.
- **Get**: *Sign in to github.com* with the list of matching passkeys (user name, entry name). Buttons: **Sign in**, **Use another device**, **Cancel**.
- When UV is needed, **Save** / **Sign in** asks for Windows Hello or the master password first.

## Channel 2: Windows passkey provider

Windows 11 lets a third-party program act as a passkey provider through the plugin authenticator API (`webauthnplugin.h`, `pluginauthenticator.idl`). Chrome and Edge on Windows call the Windows WebAuthn API, so with Erapkey enabled they show it in the system passkey dialog and in autofill without the extension.

### Requirements

- Windows 11 24H2 (build 26100) or 25H2 (26200), revision 6725 or later (the November 2025 update). Not available on Windows 10.
- Windows SDK packaging tools `MakeAppx.exe`, `MakePri.exe` and `SignTool.exe`, or their directory supplied as `-SdkBin`. The C# interop targets the first versions of the [WebAuthn Plugin APIs](https://github.com/microsoft/webauthn).
- **Package identity.** The console probe confirmed that `WebAuthNPluginAddAuthenticator` returned `0x80073D54` (`APPMODEL_ERROR_NO_PACKAGE`) on Windows 11 25H2 build 26200.8246. To reproduce from an unpackaged PowerShell, run `dotnet run --project tools/PasskeyRegistrationProbe`.

### Identity package

Erapkey's Velopack installation supplies the binaries. A **sparse MSIX** supplies the identity and COM registration. Windows registers the package for the current user and reads the logos from `Assets\` beside `Erapkey.exe`, including the logo used on the taskbar.

`scripts/Register-PasskeyProvider.ps1` packs and signs the MSIX, then calls `Add-AppxPackage -ExternalLocation`. The signing certificate must be trusted in `Cert:\LocalMachine\TrustedPeople`. On the first run, use `-TrustOnThisMachine` from an elevated Windows PowerShell under the same account that runs Erapkey. The switch lets the script create or reuse a self-signed certificate and import its public part. Later runs can reuse the trusted certificate without the switch. The MSIX is registered for the current Windows user.

`Erapkey.Desktop/Package/AppxManifest.xml` (packed into `Erapkey.Identity.msix`):

- `Identity` with the publisher of the signing certificate; `uap10:AllowExternalContent`; one `Application` with `Executable="Erapkey.exe"`, `uap10:TrustLevel="mediumIL"`, `uap10:RuntimeBehavior="win32App"`.
- `com:Extension Category="windows.comServer"` with `com:ExeServer Executable="Erapkey.exe" Arguments="-Embedding"` and `com:Class Id="<Erapkey plugin CLSID>"`.
- Capability `runFullTrust`.

`Erapkey.exe` gets an application manifest with `<msix publisher="…" packageName="…" applicationId="…"/>`, so a started `Erapkey.exe` from the install folder runs with the package identity.

The script defaults to `Erapkey.Desktop\bin\Debug\win-x64`. Debug uses its own package name and CLSID. Pass `-Configuration Release -ExternalLocation <folder>` to point the Release package at the Velopack `current\` folder. To uninstall the identity, unregister the provider in Erapkey, exit the app, and run the script with `-Unregister`.

### Provider registration

On start, when **Windows passkey provider** is on and the process has package identity:

1. Erapkey reads `WebAuthNPluginGetAuthenticatorState(clsid)` and calls `WebAuthNPluginAddAuthenticator` when the provider is absent. Registration uses:
   - the Erapkey display name and CLSID;
   - `authenticatorGetInfo` as CBOR: versions `FIDO_2_0`, `FIDO_2_1`; the AAGUID; options `rk: true`, `up: true`, `uv: true`; algorithms ES256;
   - no supported rpId list (all sites).
2. `WebAuthNPluginGetOperationSigningPublicKey` gives the key Windows signs requests with. It is read again on every start, not stored.
3. Enable Erapkey in **Windows Settings → Accounts → Passkeys → Advanced options**. The Erapkey settings button opens `ms-settings:passkeys-advancedoptions`, and the app refreshes the displayed state when it regains focus.

Turning the setting off calls `WebAuthNPluginRemoveAuthenticator` and clears the credential cache.

### COM server

`Erapkey.exe` itself is the COM server: the vault stays in one process and no second relay is needed.

- At startup (with the provider on) Erapkey calls `CoRegisterClassObject(clsid, factory, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE)`. When Erapkey is not running, Windows starts `Erapkey.exe -Embedding`: `Program.Main` treats it as a start to the tray without the main window, then registers the class object. The single-instance mutex and the interprocess window work as now.
- The class implements `IPluginAuthenticator` (`pluginauthenticator.idl`, IID `d26bcf6f-b54c-43ff-9f06-d5bf148625f7`): `MakeCredential(request, out response)`, `GetAssertion(request, out response)`, `CancelOperation(cancelRequest)`, `GetLockStatus(out status)`. A request (`WEBAUTHN_PLUGIN_OPERATION_REQUEST`) holds the window handle, a transaction ID, the request signature and the encoded CTAP2 request; a response holds the encoded CTAP2 response. The interop uses `[GeneratedComInterface]` and `ComWrappers`, as Native AOT and trimming allow.
- Calls come on an MTA thread and are dispatched to the WPF dispatcher for windows, which are owned by the window handle in the request.
- **Every request's signature is checked** with the operation signing key before anything else; a request that fails is rejected and logged. Any process of the user can activate a COM class, so this check is what keeps them from asking Erapkey to sign. The key comes as a `BCRYPT_PUBLIC_KEY_BLOB`: an RSA key is checked with PSS padding (SHA-256, 32-byte salt), an ECDSA key in the r||s form, as in Microsoft's sample. The log names both key types when the provider is registered.
- Windows checks the origin against the rpId and sends a CTAP2 request with `clientDataHash`. Erapkey decodes it with the Windows CTAP2 decoders, uses `PasskeyAuthenticator` and encodes the response with `WebAuthNEncodeMakeCredentialResponse` / `WebAuthNEncodeGetAssertionResponse`, as Microsoft's sample does. A registration whose exclude list names a passkey already in the vault fails with `NTE_EXISTS` before Windows Hello is shown.
- Lock status: *locked* while the vault is locked. A request on a locked vault shows the unlock window (the same as a browser request).
- `PasskeyConfirmWindow` shows the site and account. Erapkey uses `WebAuthNPluginPerformUserVerification` to show Windows Hello and validates the returned signature (the Windows Hello key, over the encoded request) before setting the UV flag.
- `CancelOperation` cancels the operation with the same transaction ID. Its signature over the transaction GUID is checked, but a mismatch is only logged: no document says what Windows signs there, Microsoft's sample does not check it, and a cancellation can only end a prompt.

### Credential cache

Windows lists a provider's passkeys in its dialog and in browser autofill from a cache of metadata that the provider fills: `WebAuthNPluginAuthenticatorAddCredentials`, `RemoveCredentials`, `RemoveAllCredentials`. Each item holds the credential ID, rpId, rp name, user handle, user name and display name, no key.

- Erapkey replaces the cache (remove all, add all live passkeys) after unlock and after every vault change that touches passkeys, including sync.
- The cache stays while the vault is locked, so Windows can still list the passkeys and start Erapkey, which then asks to unlock. The names of sites and accounts thus stay visible to Windows while Erapkey is locked; the setting **Show passkeys while locked** (on by default) clears the cache on lock instead.
- Turning the provider off or uninstalling clears it.

### Both channels at once

With the Windows provider enabled, the browser already shows Erapkey through Windows, and the extension would add a second dialog. So `status` reports `passkeys: "extension" | "windows" | "off"`, and the extension intercepts only when it is `extension`. Erapkey answers `windows` when the provider is registered and enabled in Windows; the user can force the extension in settings (for example, for a browser that does not use the Windows API).

## UI in Erapkey

- **Login details** shows the site, account and creation date for each live passkey. Use **Remove passkey** beside the key to remove it from Erapkey while keeping the login entry. The site's list of registered keys is managed on the site itself.
- **Login editor**: passkeys are listed read-only with **Remove**; user name and display name are editable.
- List: a passkey icon on logins that have one; search matches `RpId` and `UserName`.
- **New item** does not create passkeys: they come only from a site.
- Removing a login with a passkey warns that the site may no longer let the user sign in with it.
- **Settings → Security → Passkeys**: *Save passkeys from the browser* (extension channel), *Windows passkey provider* with its state (not supported on this Windows / not registered / turned off in Windows → **Open Windows settings** / on), *Show passkeys while locked*.

## Security

- Private keys stay in the vault and in `Erapkey.exe`; signing happens there.
- The browser channel trusts the origin from `sender.origin` and checks the rpId in Erapkey; the page can affect neither. A compromised extension can ask for signatures only for the sites the user visits, after a confirmation in Erapkey, as with passwords.
- The Windows channel trusts Windows for the origin check and verifies the signature of every request.
- No silent operation: every create and get is a user action. Passkeys are not used while the vault is locked.
- UV is never claimed without a check.
- Passkeys are as safe as the vault: anyone with the master password (and the vault file) can sign in. This is the trade-off of synced passkeys and is the same for every password manager.

## Development

- The authenticator is tested on any Windows by the unit tests (Fido2NetLib plays the site).
- The Windows channel needs Windows 11 24H2 or later. It is built on any machine and run on the Windows 11 one with [webauthn.io](https://webauthn.io) and the Debug instance. Microsoft's [Passkey Manager sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/passkeymanager/) is the reference for registration and the COM server. Debug builds use their own CLSID and package name, so they do not replace the installed provider.
- The browser channel, when it comes, is tested with the Debug instance (`Erapkey.Dev`, `com.erapkey.host.dev`).

To test in Chrome or Edge on Windows 11:

1. Build Debug and run `.\scripts\Register-PasskeyProvider.ps1 -TrustOnThisMachine` from an elevated Windows PowerShell. Start `Erapkey.Desktop\bin\Debug\win-x64\Erapkey.exe` in a normal desktop session.
2. Unlock the Debug vault. In **Erapkey → Settings → Security**, register the Windows passkey provider, then open Windows passkey settings and enable **Erapkey (Dev)**.
3. Open [webauthn.io](https://webauthn.io), enter a fresh test username and click **Register**. Choose **Erapkey (Dev)** in the Windows passkey dialog and confirm with Windows Hello.
4. Check that the login displays the new passkey. Click **Authenticate** with the same username. Repeat after locking or exiting Erapkey to exercise vault unlock and COM activation. With **Show passkeys while the vault is locked** enabled, Windows can offer cached accounts while the vault is closed.

## Implementation order

1. **Core**: `PasskeyData`, vault version 7, merge and backup restore of passkeys, `PasskeyAuthenticator`, tests with Fido2NetLib.
2. **Probe on Windows 11**: a console program that calls `WebAuthNPluginAddAuthenticator` without a package and reports the result. Decides whether the identity package is needed.
3. **Identity package** (if step 2 says so): manifest, `scripts/Register-PasskeyProvider.ps1` with the self-signed certificate, `<msix>` in the application manifest of `Erapkey.exe`.
4. **Windows provider**: interop for `webauthnplugin.h` and `IPluginAuthenticator`, the COM class object in `Erapkey.exe`, request signature check, UV, vault operations for passkeys, credential cache, `PasskeyConfirmWindow`.
5. **Desktop UI**: passkeys in login details and editor (view, remove, move), search, settings section with the provider state.
6. **Browser channel** (optional): requests and `features`, UV through Windows Hello, the extension's MAIN world and relay scripts, fallback, rpId rules; then conditional mediation with the inline menu.
7. README and [browser-extension.md](browser-extension.md) updated.

## Later

- `prf` / `hmac-secret`: a per-passkey random secret, so sites that encrypt with passkeys work.
- EdDSA (`-8`) through BouncyCastle, RS256 (`-257`).
- Import and export in the FIDO Credential Exchange Format (CXF); the stored fields above map to its passkey item.
- Firefox, together with step 7 of the browser extension.
- macOS and iOS providers (AuthenticationServices), reusing `PasskeyAuthenticator`.
- Hybrid (phone) sign-in, if Windows exposes it to plugins.

## Open questions

- Complete create, sign-in and cancellation on Windows with the registered sparse package. The probe established the identity requirement, and the Microsoft sample defines verification over the encoded make/get request with SHA-256. The log shows whether a live cancellation carries a signature over the transaction GUID; if it does, the check can become strict.
- If Erapkey is ever given to other people: which code signing option (a certificate or a signing service).
- For the browser channel: whether the Chrome Web Store and Edge Add-ons accept the wider content script permission without extra review delays.
