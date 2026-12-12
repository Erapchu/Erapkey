# Spec Delta

## Purpose

Defines the contract between the SwiftUI iPhone app and Erapkey.Core: how the app opens a vault session, sends commands, receives results and events, and where secrets live while the vault is unlocked.

## ADDED Requirements

### Requirement: Core is the single implementation of vault logic
The iPhone app SHALL read, write, encrypt, merge and sync the vault only through Erapkey.Core via the bridge. The Swift code MUST NOT implement the vault file format, encryption, merge, trash or group rules itself.

#### Scenario: Vault written on iPhone opens on Windows
- **WHEN** an entry is added on the iPhone and the vault is synced
- **THEN** the Windows app opens and merges that vault without any conversion

#### Scenario: Vault written on Windows opens on iPhone
- **WHEN** the iPhone app unlocks a vault file last written by the Windows app with the same master password
- **THEN** every non-trashed entry, group and setting stored in the vault is available on the iPhone

### Requirement: Session holds the vault key
The bridge SHALL provide a session that is unlocked once and then serves commands without the master password. The vault key MUST stay in Core memory and MUST NOT be returned to Swift except as an opaque wrapped value for biometric unlock.

#### Scenario: Commands after unlock
- **WHEN** a session was unlocked with the master password
- **THEN** list, read, edit and sync commands succeed without the master password being sent again

#### Scenario: Commands while locked
- **WHEN** any vault command is sent to a locked session
- **THEN** the bridge returns a "locked" error and no vault data

### Requirement: Lock clears the session
Locking a session SHALL zero the vault key and drop the decrypted vault in Core, and SHALL cancel the session's running cloud transfers.

#### Scenario: Lock during sync
- **WHEN** the app locks the session while a sync is running
- **THEN** the sync is cancelled, the local vault file stays valid, and later commands return "locked"

### Requirement: Commands return structured results or errors
Each bridge command SHALL return either a result or an error with a stable code (such as locked, wrong_password, unsupported_vault_version, not_found, conflict, network, cancelled) and a message. A failing command MUST NOT crash the app.

#### Scenario: Wrong master password
- **WHEN** unlock is called with a wrong password
- **THEN** the result is the error code wrong_password and the session stays locked

#### Scenario: Unexpected exception in Core
- **WHEN** Core throws an exception the bridge does not map
- **THEN** the result is an error with a generic code and the app stays running

### Requirement: Secrets are returned only on request
List and search results SHALL NOT contain secret fields: passwords, card number, CVV, PIN, private keys or TOTP secrets. A secret SHALL be returned only by a command that names that one entry and field.

#### Scenario: Listing entries
- **WHEN** the app requests the entry list
- **THEN** each item carries display fields only (title, kind, website, username, group, masked card number), and no secret values

#### Scenario: Copying a password
- **WHEN** the app asks for the password of one entry to copy it
- **THEN** only that field of that entry is returned

### Requirement: Memory returned by the bridge is released by the caller
Every buffer the bridge returns to Swift SHALL be released through the bridge's free function exactly once. The bridge MUST NOT keep references to buffers it has handed out.

#### Scenario: Result buffer lifetime
- **WHEN** Swift has decoded a command result
- **THEN** Swift frees the buffer, and repeated commands do not grow process memory

### Requirement: Long operations report progress as events
The bridge SHALL deliver sync stage changes and vault-changed notifications to the app as events. The UI MUST be able to show them without polling.

#### Scenario: Sync progress
- **WHEN** a sync with Yandex Disk runs
- **THEN** the app receives stage events (such as downloading, merging, uploading) and a final event when it ends

### Requirement: Bridge version is checked at startup
The bridge SHALL report its contract version. The app MUST refuse to open a vault when the version does not match the one it was built for.

#### Scenario: Mismatched bridge
- **WHEN** the app starts with a bridge whose contract version differs from the expected one
- **THEN** the app shows an error screen and does not unlock any vault
