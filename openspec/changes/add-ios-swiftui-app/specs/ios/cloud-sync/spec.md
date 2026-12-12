# Spec Delta

## Purpose

Defines how the iPhone app connects Yandex Disk and Google Drive and syncs the vault with them. The result is the same as a desktop sync, so the iPhone is one more equal participant next to the Windows machines.

## ADDED Requirements

### Requirement: Connect a cloud account in the system browser sheet
The app SHALL connect Yandex Disk and Google Drive with OAuth authorization code and PKCE. It SHALL show the provider's sign-in page in the system authentication sheet, and MUST NOT ask for the provider password in its own UI.

#### Scenario: Connect Yandex Disk
- **WHEN** the owner taps Connect for Yandex Disk and approves access on the Yandex page
- **THEN** the sheet closes, the account shows as connected with the account name, and sync becomes available

#### Scenario: Sign-in cancelled
- **WHEN** the owner closes the sign-in sheet without approving
- **THEN** the account stays disconnected and no error dialog other than a short notice is shown

### Requirement: Tokens are kept in the Keychain
The app SHALL store cloud tokens only in the device Keychain, readable only by this app on this device and only while the device is unlocked. Disconnecting an account MUST delete its tokens.

#### Scenario: Disconnect
- **WHEN** the owner disconnects Google Drive
- **THEN** its tokens are removed from the Keychain and the account shows as disconnected after an app restart

#### Scenario: Device restore to a new phone
- **WHEN** the app data is restored from a backup onto another iPhone
- **THEN** cloud accounts show as disconnected and must be connected again

### Requirement: Two-way sync with desktop merge rules
A sync SHALL download the cloud vault, merge it into the local one with the same rules as the Windows app, and upload the result when the cloud copy is missing changes. It SHALL report what was added, changed and removed.

#### Scenario: Change on Windows reaches the iPhone
- **WHEN** an entry was edited on Windows and synced, and the owner syncs on the iPhone
- **THEN** the iPhone shows the edited entry and the sync summary lists one changed entry

#### Scenario: Concurrent upload by another device
- **WHEN** another device uploads a new cloud vault while the iPhone sync is merging
- **THEN** the iPhone does not overwrite it, downloads it again, and merges once more before uploading

### Requirement: Cloud vault with a different password
When the cloud vault cannot be opened with the local vault key, the sync SHALL ask the owner for the cloud vault's password and continue with it. Cancelling MUST leave both copies unchanged.

#### Scenario: Different master password in the cloud
- **WHEN** the cloud vault was encrypted with another master password
- **THEN** the app asks for that password, and after it is entered the sync completes

### Requirement: Sync is started by the owner
Sync SHALL run when the owner starts it, from settings or by pulling down the entry list. The time of the last successful sync SHALL be shown per account. The app SHALL show progress while it runs and MUST allow only one sync at a time.

#### Scenario: Pull to refresh
- **WHEN** a cloud account is connected and the owner pulls down the entry list
- **THEN** a sync with that account runs and the list refreshes when it ends

#### Scenario: Offline
- **WHEN** the owner starts a sync without network access
- **THEN** the app reports a network error and the local vault is unchanged

### Requirement: Sync stops when the vault locks
A running sync SHALL be cancelled when the vault locks, including when the app goes to the background. The local vault file MUST stay valid.

#### Scenario: App backgrounded during upload
- **WHEN** the owner switches away from the app during an upload
- **THEN** the upload is cancelled, and the next sync completes normally
