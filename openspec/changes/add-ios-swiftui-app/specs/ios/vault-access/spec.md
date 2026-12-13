# Spec Delta

## Purpose

Defines how the owner gets into the Erapkey vault on an iPhone: first-run setup, unlock with the master password or biometrics, and how and when the vault locks again.

## ADDED Requirements

### Requirement: Vault lives inside the app container
The iPhone app SHALL keep its vault file, backups, settings and cache in its own app container. It MUST NOT write them to locations shared with other apps.

#### Scenario: Files app access
- **WHEN** the owner browses the Files app
- **THEN** the vault and its backups do not appear there unless the owner exported them explicitly

### Requirement: First run offers create, import or cloud
When no vault exists on the device, the app SHALL offer three choices: create a new vault with a master password, import an existing vault file, or connect a cloud account and get the vault from it.

#### Scenario: Import a vault file
- **WHEN** the owner picks an Erapkey vault file from Files and enters its master password
- **THEN** the file is copied into the app container, unlocked, and the vault list is shown

#### Scenario: Import with a wrong password
- **WHEN** the owner picks a vault file and enters a wrong master password
- **THEN** the app says the password is wrong, keeps nothing from the picked file, and stays on the first-run screen

#### Scenario: Get the vault from the cloud
- **WHEN** the owner connects Yandex Disk or Google Drive and enters the master password of the cloud vault
- **THEN** a local vault is created with that password, the cloud vault is merged into it, and the vault list is shown

#### Scenario: Create a new vault
- **WHEN** the owner chooses to create a vault and enters and confirms a master password
- **THEN** an empty vault encrypted with that password is created and opened

### Requirement: Unlock with the master password
The app SHALL unlock an existing vault with its master password. It SHALL keep the password field empty after each attempt.

#### Scenario: Correct password
- **WHEN** the owner enters the correct master password
- **THEN** the vault list is shown

#### Scenario: Newer vault format
- **WHEN** the vault was written by a newer Erapkey version that this app does not support
- **THEN** the app says the vault needs a newer app version and does not change the file

### Requirement: Biometric unlock
When the owner turns it on, the app SHALL unlock with Face ID or Touch ID. It uses the vault key kept in the Keychain, readable only after a successful biometric check on this device. Enrolling a new face or finger MUST invalidate it.

#### Scenario: Unlock with Face ID
- **WHEN** biometric unlock is on and the owner passes Face ID at the unlock screen
- **THEN** the vault opens without the master password

#### Scenario: Biometrics changed
- **WHEN** a new face or fingerprint was enrolled on the device since biometric unlock was turned on
- **THEN** biometric unlock fails, the app asks for the master password, and turning biometric unlock on again is required

#### Scenario: Biometric unlock cancelled
- **WHEN** the owner cancels the Face ID prompt
- **THEN** the unlock screen with the master password field is shown

### Requirement: Master password is required periodically
Biometric unlock SHALL stop working 14 days after the last unlock with the master password, as on Windows. A master-password unlock MUST renew it.

#### Scenario: Fourteen days passed
- **WHEN** the last master-password unlock was more than 14 days ago
- **THEN** the app asks for the master password instead of offering Face ID

### Requirement: Lock on demand and when leaving the app
The app SHALL lock the vault when the owner taps Lock and when the app moves to the background. The app switcher snapshot MUST NOT show vault content.

#### Scenario: App sent to background
- **WHEN** the owner switches to another app while the vault is open
- **THEN** the vault locks, the app switcher shows a blank or branded screen, and returning shows the unlock screen

### Requirement: Lock after idle time
The app SHALL lock the vault after the idle timeout chosen in settings, counted from the last touch in the app. A timeout of "never" MUST disable only the idle lock, not the lock on background.

#### Scenario: Idle timeout reached
- **WHEN** the vault is open, the idle timeout is five minutes, and the owner does not touch the app for five minutes
- **THEN** the vault locks and the unlock screen is shown
