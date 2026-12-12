# Spec Delta

## Purpose

Defines the settings of the iPhone app: appearance and language, security options, backups and restore, master password change, and resetting the app on a device. Each matches its Windows counterpart where one exists.

## ADDED Requirements

### Requirement: Appearance follows the system or a chosen theme
The app SHALL offer system, light and dark appearance. The choice MUST apply at once and persist across launches.

#### Scenario: Dark theme chosen
- **WHEN** the owner picks dark appearance while the system is light
- **THEN** the app switches to dark immediately and stays dark after a restart

### Requirement: Language
The app SHALL show its UI in English or Russian, following the system language by default or the owner's choice. It SHALL use the texts the Windows app uses where the same text exists.

#### Scenario: Russian chosen
- **WHEN** the owner picks Russian
- **THEN** the app's screens, buttons and messages are shown in Russian

### Requirement: Idle lock timeout
The app SHALL offer the idle lock timeouts of the Windows app (never, 5, 10, 15 and 30 minutes, 1 and 2 hours), and SHALL apply the chosen value from the next touch.

#### Scenario: Change timeout
- **WHEN** the owner sets the idle lock timeout to 10 minutes
- **THEN** the vault locks after 10 minutes without touches

### Requirement: Biometric unlock toggle
The app SHALL let the owner turn biometric unlock on, after confirming with the master password, and off. Turning it off MUST delete the wrapped key from the Keychain.

#### Scenario: Turn on Face ID
- **WHEN** the owner turns on Face ID unlock and enters the master password
- **THEN** the next unlock offers Face ID

#### Scenario: No biometrics enrolled
- **WHEN** the device has no Face ID or Touch ID enrolled
- **THEN** the toggle is unavailable and the app says why

### Requirement: Backups and restore
The app SHALL keep local vault backups with the same rules as the Windows app, list them with date and reason, and restore a chosen one after confirmation. Restore MUST keep a backup of the current vault first.

#### Scenario: Restore a backup
- **WHEN** the owner restores a backup from three days ago and confirms
- **THEN** a backup of the current vault is made, entries from the backup are applied as on Windows, and the list refreshes

### Requirement: Export the vault file
The app SHALL export the encrypted vault file or a backup to a location the owner picks in Files. It MUST NOT export decrypted data.

#### Scenario: Export to Files
- **WHEN** the owner exports the vault and picks a folder in Files
- **THEN** the encrypted vault file is saved there and can be opened by the Windows app with the master password

### Requirement: Change the master password
The app SHALL change the master password after checking the current one. Biometric unlock data and cloud copies MUST keep working: the biometric key is replaced, and the cloud vault is handled on the next sync with the cloud-password prompt.

#### Scenario: Password changed
- **WHEN** the owner enters the current password and a confirmed new one
- **THEN** the vault opens only with the new password, and Face ID unlock still works if it was on

#### Scenario: Wrong current password
- **WHEN** the current password entered is wrong
- **THEN** nothing changes and the app says the password is wrong

### Requirement: Reset the app on this device
The app SHALL offer to remove all Erapkey data from this device after a confirmation that names what is lost. This covers the vault, backups, settings, cloud tokens and the biometric key. Cloud copies MUST NOT be touched.

#### Scenario: Reset
- **WHEN** the owner confirms the reset
- **THEN** the app returns to the first-run screen, and its Keychain items and files are gone

### Requirement: About
The app SHALL show its version and the bundled Core version, and links to the project's licenses.

#### Scenario: Version shown
- **WHEN** the owner opens About
- **THEN** the app version and build number match the GitHub release the `.ipa` came from
